using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using Orbbec;
using UnityEngine;

// 인식된 손 하나 (Leap Motion 의 Hand 에서 쓰던 값만 담는다)
public struct GeminiHand
{
    // 화면 위치 0~1 (컬러 영상 기준, 왼쪽 아래 0,0, 뒤집기 적용)
    public Vector2 viewport;
    // 손바닥 3D 위치 (m). Leap 의 PalmPosition 과 같은 축: x = 오른쪽, y = 높이(카메라에서의 거리), z = 앞뒤
    public Vector3 palmPosition;
    // 손바닥까지 거리 (mm, 0 = 이번 프레임에 못 읽음)
    public float depthMm;
    // 펴진 손가락 수 (0~5)
    public int fingers;
    // 주먹인지 (fingers <= geminiFistMaxFingers)
    public bool isFist;
    // 모델의 손 확신도 (0~1)
    public float score;
    // 컬러 영상 픽셀 위치 (미리보기용)
    public Vector2 imagePosition;
}

// Orbbec Gemini 2 로 손을 인식한다 (Leap Motion 대신). 카메라를 위로 향하게 두고 그 위에서 손을 움직이는 배치.
// Gemini2Test 프로젝트에서 시험한 GeminiHandTracker 를 PlateTectonic(Unity 2022.3)에 맞게 옮긴 것.
//
//  - 작업 스레드: 장치 열기, 컬러(640x360 RGB) + 깊이(640x400, 컬러에 맞춰 하드웨어 정렬) 받기.
//  - 메인 스레드: 컬러 영상을 MediaPipe 손 모델(BlazeHandModel, Sentis GPU)에 넣어 손을 최대 2개 찾고,
//               관절 21개로 손가락 수·주먹을 판정, 손바닥 주변 깊이로 높이(mm)를 읽는다.
//  - 장치가 없거나 끊기면 geminiReconnectSeconds 마다 다시 연다.
//  - 멈출 때(OnDisable, 앱 종료, 에디터 스크립트 다시 불러오기 전) 반드시 스트림을 멈추고 장치를 닫는다.
//    Orbbec SDK 는 Stop 없이 두면 장치를 계속 잡고 있고, 에디터가 스크립트를 다시 불러오다 멈출 수 있다.
//
// 플레이어마다 하나씩 둔다 (playerIndex 0 = P1, 1 = P2). 장치 시리얼은 gameData.json 의 P1SerialNum / P2SerialNum.
//  - P1 시리얼이 비어 있으면 P2 가 쓰지 않는 첫 장치를 쓴다. P2 시리얼이 비어 있으면 P2 는 사용 안 함.
public class GeminiHandTracker : MonoBehaviour
{
    private const int ColorWidth = 640, ColorHeight = 360;   // 16:9 가 시야가 넓다 (약 86도)
    private const int MaxHands = 2;

    [Tooltip("0 = P1, 1 = P2")]
    [SerializeField] private int playerIndex = 0;
    [Tooltip("관절을 그린 컬러 미리보기 텍스처를 만든다 (확인용)")]
    [SerializeField] private bool makePreview = false;

    [Header("손 모델 (MediaPipe BlazeHand, Assets/2.Model/BlazeHand)")]
    [SerializeField] private Unity.Sentis.ModelAsset handDetectorModel;
    [SerializeField] private Unity.Sentis.ModelAsset handLandmarkerModel;
    [SerializeField] private TextAsset handAnchors;

    // ── 결과 (메인 스레드에서 읽기) ──
    public IReadOnlyList<GeminiHand> Hands => hands;
    public int HandCount => hands.Count;
    public bool IsConnected => connected;
    public string Status { get { lock (gate) return status; } }
    public string DeviceSerial { get { lock (gate) return connected ? serial : ""; } }
    public float Fps { get; private set; }
    public Texture2D Preview { get; private set; }
    public int PlayerIndex => playerIndex;
    // 미리보기(관절 그림)를 만들지. 설정창이 열려 있을 때만 켠다 (매 프레임 픽셀을 그려 조금 무겁다).
    public bool MakePreview { get => makePreview; set => makePreview = value; }
    public IReadOnlyList<BlazeHandModel.Result> ModelHands => modelHands;

    private static readonly int[] Bones =
    {
        0, 1, 1, 2, 2, 3, 3, 4, 0, 5, 5, 6, 6, 7, 7, 8, 5, 9, 9, 10, 10, 11, 11, 12,
        9, 13, 13, 14, 14, 15, 15, 16, 13, 17, 17, 18, 18, 19, 19, 20, 0, 17,
    };

    private readonly List<GeminiHand> hands = new List<GeminiHand>();
    private readonly List<BlazeHandModel.Result> modelResults = new List<BlazeHandModel.Result>();
    private readonly List<BlazeHandModel.Result> modelHands = new List<BlazeHandModel.Result>();

    // 작업 스레드와 주고받는 값
    private readonly object gate = new object();
    private Thread worker;
    private volatile bool running;
    private volatile bool connected;
    private string status = "시작 전";
    private string serial = "";
    private string wantedSerial = "";
    private string otherSerial = "";
    private bool enabledForPlayer = true;
    private float reconnectSeconds = 3f;
    private bool flipX, flipY;
    private byte[] sharedColor, mainColor;       // RGB24, 텍스처 순서 (아래 줄부터, 뒤집기 적용)
    private ushort[] sharedAligned, mainAligned; // 컬러에 맞춘 깊이 mm (같은 순서)
    private int colorSerial, lastColorSerial;
    private float colorFx, colorFy, colorCx, colorCy;
    private bool flipXNow, flipYNow;

    // 모델
    private BlazeHandModel model;
    private bool modelFailed, modelBusy;
    private Texture2D inputTexture;
    private Color32[] previewPixels;
    private float modelScore = 0.5f;
    private int fistMaxFingers = 1;
    private int framesSinceFps;
    private float fpsTimer;

    private static readonly List<GeminiHandTracker> active = new List<GeminiHandTracker>();

    private void OnEnable()
    {
        ReadSettings();
        active.Add(this);
        running = true;
        worker = new Thread(Run) { IsBackground = true, Name = $"GeminiHand P{playerIndex + 1}" };
        worker.Start();
    }

    private void OnDisable()
    {
        active.Remove(this);
        StopAllCoroutines();
        modelBusy = false;
        StopWorker();
        hands.Clear();
        modelHands.Clear();
    }

    private void StopWorker()
    {
        running = false;
        if (worker != null && worker.IsAlive && !worker.Join(3000))
            Debug.LogWarning($"[GeminiHand P{playerIndex + 1}] 작업 스레드가 3초 안에 끝나지 않음");
        worker = null;
        connected = false;
    }

    // 앱 종료, 에디터 스크립트 다시 불러오기 직전에 모든 장치를 닫는다
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void RegisterShutdown()
    {
        active.Clear();
        Application.quitting -= StopAll;
        Application.quitting += StopAll;
#if UNITY_EDITOR
        UnityEditor.AssemblyReloadEvents.beforeAssemblyReload -= StopAll;
        UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += StopAll;
#endif
    }

    private static void StopAll()
    {
        foreach (var t in active.ToArray()) if (t != null) t.StopWorker();
        active.Clear();
    }

    private void OnDestroy()
    {
        StopAllCoroutines();
        model?.Dispose();
        model = null;
        if (Preview != null) Destroy(Preview);
        if (inputTexture != null) Destroy(inputTexture);
    }

    // 설정(gameData.json)을 매 프레임 복사해 둔다. 설정창에서 바꾸면 바로 반영된다.
    private void ReadSettings()
    {
        var data = DeviceSettingManager.instance != null ? DeviceSettingManager.instance.jsondata : null;
        string wanted = "", other = "";
        if (data != null)
        {
            wanted = ((playerIndex == 0 ? data.P1SerialNum : data.P2SerialNum) ?? "").Trim();
            other = ((playerIndex == 0 ? data.P2SerialNum : data.P1SerialNum) ?? "").Trim();
            modelScore = Mathf.Clamp(data.geminiModelScore, 0.05f, 0.99f);
            fistMaxFingers = data.geminiFistMaxFingers;
        }
        lock (gate)
        {
            wantedSerial = wanted;
            otherSerial = other;
            enabledForPlayer = playerIndex == 0 || wanted.Length > 0;
            reconnectSeconds = data != null ? Mathf.Max(0.5f, data.geminiReconnectSeconds) : 3f;
            flipX = data != null && data.geminiFlipX;
            flipY = data != null && data.geminiFlipY;
        }
    }

    private void SetStatus(string text, bool log, bool warning = false)
    {
        lock (gate) status = text;
        if (!log) return;
        string line = $"[GeminiHand P{playerIndex + 1}] {text}";
        if (warning) Debug.LogWarning(line); else Debug.Log(line);
    }

    // ── 메인 스레드: 모델 ─────────────────────────────

    private void Update()
    {
        ReadSettings();

        bool fresh = false;
        lock (gate)
        {
            if (colorSerial != lastColorSerial && sharedColor != null)
            {
                lastColorSerial = colorSerial;
                (mainColor, sharedColor) = (sharedColor, mainColor);
                (mainAligned, sharedAligned) = (sharedAligned, mainAligned);
                fresh = true;
            }
        }

        if (!connected) { hands.Clear(); modelHands.Clear(); }
        else if (fresh && mainColor != null)
        {
            if (inputTexture == null)
                inputTexture = new Texture2D(ColorWidth, ColorHeight, TextureFormat.RGB24, false) { name = "GeminiHandColor", wrapMode = TextureWrapMode.Clamp };
            inputTexture.LoadRawTextureData(mainColor);
            inputTexture.Apply(false);
            if (makePreview) DrawPreview();

            if (model == null && !modelFailed) CreateModel();
            if (model != null && !modelBusy) StartCoroutine(RunModel(mainAligned));
        }

        fpsTimer += Time.unscaledDeltaTime;
        if (fpsTimer >= 1f) { Fps = framesSinceFps / fpsTimer; framesSinceFps = 0; fpsTimer = 0f; }
    }

    private void CreateModel()
    {
        if (handDetectorModel == null || handLandmarkerModel == null || handAnchors == null)
        {
            modelFailed = true;
            SetStatus("손 모델 파일이 연결되지 않음 - GeminiHandTracker 인스펙터 확인", true, true);
            return;
        }
        try
        {
            model = new BlazeHandModel(handDetectorModel, handLandmarkerModel, handAnchors);
            Debug.Log($"[GeminiHand P{playerIndex + 1}] 손 모델 준비됨 (MediaPipe BlazeHand, 최대 {MaxHands}손)");
        }
        catch (Exception e)
        {
            modelFailed = true;
            SetStatus($"손 모델 불러오기 실패: {e.Message}", true, true);
        }
    }

    private IEnumerator RunModel(ushort[] aligned)
    {
        modelBusy = true;
        yield return model.Detect(inputTexture, MaxHands, modelScore, 0.5f, modelResults);
        modelBusy = false;
        if (!connected) yield break;
        ApplyResults(aligned);
        framesSinceFps++;
    }

    private void ApplyResults(ushort[] aligned)
    {
        hands.Clear();
        modelHands.Clear();
        foreach (var r in modelResults)
        {
            // 손바닥 중심 = 손목과 네 손가락 뿌리의 평균
            Vector2 palm = (r.image[0] + r.image[5] + r.image[9] + r.image[13] + r.image[17]) / 5f;
            float palmSizePx = Vector2.Distance(r.image[0], r.image[9]);
            float depthMm = SampleHandDepth(aligned, r, palm, palmSizePx);
            int fingers = BlazeHandModel.CountExtendedFingers(r.world);

            // 3D 위치: 텍스처 좌표(뒤집기 적용) → 원래 영상 좌표로 되돌려 컬러 카메라 내부값으로 계산
            float u = flipXNow ? ColorWidth - 1 - palm.x : palm.x;
            float vTop = flipYNow ? palm.y : ColorHeight - 1 - palm.y;
            float z = depthMm / 1000f;
            hands.Add(new GeminiHand
            {
                viewport = new Vector2(Mathf.Clamp01(palm.x / ColorWidth), Mathf.Clamp01(palm.y / ColorHeight)),
                palmPosition = colorFx > 0f && z > 0f ? new Vector3((u - colorCx) * z / colorFx, z, (vTop - colorCy) * z / colorFy) : new Vector3(0f, z, 0f),
                depthMm = depthMm,
                fingers = fingers,
                isFist = fingers <= fistMaxFingers,
                score = r.presence,
                imagePosition = palm,
            });
            modelHands.Add(r);
        }
        // 화면 왼쪽 손부터 (관절 목록도 같은 순서로). Leap 코드의 "Hands[1] = 오른쪽 손" 과 맞춘다.
        for (int i = 1; i < hands.Count; i++)
            if (hands[i].viewport.x < hands[i - 1].viewport.x)
            {
                (hands[i], hands[i - 1]) = (hands[i - 1], hands[i]);
                (modelHands[i], modelHands[i - 1]) = (modelHands[i - 1], modelHands[i]);
            }
    }

    // 손바닥 중심과 손목·손가락 뿌리 5곳 주변 깊이를 모아 중앙값을 쓴다 (한 곳만 보면 구멍(0)에 자주 걸림).
    // 그래도 값이 없으면 직전 프레임에서 가까이 있던 손의 거리를 0.5초까지 이어 쓴다.
    private readonly List<(Vector2 pos, float depth, float time)> lastDepths = new List<(Vector2, float, float)>();
    private readonly List<int> depthSamples = new List<int>();
    private static readonly int[] PalmJoints = { 0, 5, 9, 13, 17 };
    private float SampleHandDepth(ushort[] aligned, BlazeHandModel.Result r, Vector2 palm, float palmSizePx)
    {
        depthSamples.Clear();
        int radius = Mathf.Max(2, (int)(palmSizePx * 0.12f));
        AddDepthSamples(aligned, palm, radius);
        foreach (int k in PalmJoints) AddDepthSamples(aligned, r.image[k], radius);

        float depth = 0f;
        if (depthSamples.Count >= 5)
        {
            depthSamples.Sort();
            depth = depthSamples[depthSamples.Count / 2];
        }

        float now = Time.unscaledTime;
        lastDepths.RemoveAll(e => now - e.time > 0.5f);
        int nearest = -1; float best = palmSizePx * 1.5f;
        for (int i = 0; i < lastDepths.Count; i++)
        {
            float dist = Vector2.Distance(lastDepths[i].pos, palm);
            if (dist < best) { best = dist; nearest = i; }
        }
        if (depth <= 0f && nearest >= 0) return lastDepths[nearest].depth;
        if (depth > 0f)
        {
            if (nearest >= 0) lastDepths.RemoveAt(nearest);
            lastDepths.Add((palm, depth, now));
        }
        return depth;
    }

    private void AddDepthSamples(ushort[] aligned, Vector2 p, int radius)
    {
        if (aligned == null) return;
        int cx = Mathf.RoundToInt(p.x), cy = Mathf.RoundToInt(p.y);
        for (int y = cy - radius; y <= cy + radius; y++)
            for (int x = cx - radius; x <= cx + radius; x++)
            {
                if (x < 0 || x >= ColorWidth || y < 0 || y >= ColorHeight) continue;
                int v = aligned[y * ColorWidth + x];
                if (v > 0) depthSamples.Add(v);
            }
    }

    // 컬러 영상 위에 손 관절을 그린다 (초록 = 편 손, 빨강 = 주먹)
    private void DrawPreview()
    {
        int n = ColorWidth * ColorHeight;
        if (previewPixels == null || previewPixels.Length != n) previewPixels = new Color32[n];
        for (int i = 0; i < n; i++) previewPixels[i] = new Color32(mainColor[i * 3], mainColor[i * 3 + 1], mainColor[i * 3 + 2], 255);
        for (int h = 0; h < modelHands.Count && h < hands.Count; h++)
        {
            var r = modelHands[h];
            var color = hands[h].isFist ? new Color32(255, 60, 60, 255) : new Color32(60, 255, 110, 255);
            for (int b = 0; b < Bones.Length; b += 2) Line(r.image[Bones[b]], r.image[Bones[b + 1]], color);
            foreach (var k in r.image) Dot(k, 3, new Color32(255, 255, 255, 255));
            Dot(hands[h].imagePosition, 6, color);
        }
        if (Preview == null) Preview = new Texture2D(ColorWidth, ColorHeight, TextureFormat.RGBA32, false) { name = "GeminiHandPreview" };
        Preview.SetPixels32(previewPixels);
        Preview.Apply(false);
    }

    private void Line(Vector2 a, Vector2 b, Color32 c)
    {
        int steps = Mathf.CeilToInt(Vector2.Distance(a, b));
        for (int i = 0; i <= steps; i++) Dot(Vector2.Lerp(a, b, steps == 0 ? 0f : i / (float)steps), 1, c);
    }

    private void Dot(Vector2 p, int r, Color32 c)
    {
        int cx = Mathf.RoundToInt(p.x), cy = Mathf.RoundToInt(p.y);
        for (int y = cy - r; y <= cy + r; y++)
            for (int x = cx - r; x <= cx + r; x++)
                if (x >= 0 && x < ColorWidth && y >= 0 && y < ColorHeight) previewPixels[y * ColorWidth + x] = c;
    }

    // ── 작업 스레드: 장치 ─────────────────────────────

    // 연결된 Gemini 장치 시리얼 목록 (설정창 장치 선택용). 실패하면 빈 목록.
    public static List<string> ListDeviceSerials()
    {
        var serials = new List<string>();
        try
        {
            using (var context = new Context())
            using (var list = context.QueryDeviceList())
            {
                int count = (int)list.DeviceCount();
                for (int i = 0; i < count; i++)
                {
                    string sn = (list.SerialNumber((uint)i) ?? "").Trim();
                    if (sn.Length > 0 && !serials.Contains(sn)) serials.Add(sn);
                }
            }
        }
        catch (Exception e) { Debug.LogWarning("[GeminiHand] 장치 목록 조회 실패: " + e.Message); }
        return serials;
    }

    private void Run()
    {
        string lastFailure = null;
        byte[] raw = null, colorRaw = null;
        ushort[] mm = null;

        while (running)
        {
            string wanted, other; bool enabledNow; float reconnect;
            lock (gate) { wanted = wantedSerial; other = otherSerial; enabledNow = enabledForPlayer; reconnect = reconnectSeconds; }

            if (!enabledNow)
            {
                SetStatus("사용 안 함 (장치 미지정)", false);
                SleepWhileRunning(1f);
                continue;
            }

            Context context = null; DeviceList list = null; Device device = null;
            Pipeline pipeline = null; Config config = null; bool started = false;
            try
            {
                SetStatus("장치 찾는 중", false);
                context = new Context();
                Context.SetLoggerSeverity(LogSeverity.OB_LOG_SEVERITY_WARN);
                list = context.QueryDeviceList();
                int count = (int)list.DeviceCount();
                if (count == 0) throw new NoDeviceException("연결된 Gemini 장치 없음");
                if (wanted.Length > 0)
                {
                    // 목록에 없는 시리얼로 GetDeviceBySN 을 부르면 빈 핸들이 와서 먼저 확인한다
                    // (Leap 버전에서 저장된 예전 시리얼이 남아 있을 수도 있다)
                    bool found = false;
                    for (int i = 0; i < count && !found; i++) found = (list.SerialNumber((uint)i) ?? "").Trim() == wanted;
                    if (!found) throw new NoDeviceException($"시리얼 {wanted} 장치 없음 (설정창에서 장치를 다시 고르세요)");
                    device = list.GetDeviceBySN(wanted);
                    if (device == null) throw new NoDeviceException($"시리얼 {wanted} 장치 없음");
                }
                else
                {
                    // P1 시리얼 미지정: 다른 플레이어가 쓰지 않는 첫 장치
                    for (int i = 0; i < count && device == null; i++)
                        if ((list.SerialNumber((uint)i) ?? "").Trim() != other) device = list.GetDevice((uint)i);
                    if (device == null) throw new NoDeviceException("남는 Gemini 장치 없음");
                }

                string sn, conn;
                using (var info = device.GetDeviceInfo()) { sn = info.SerialNumber(); conn = info.ConnectionType(); }
                lock (gate) serial = sn;

                pipeline = new Pipeline(device);
                config = new Config();
                using (var profiles = pipeline.GetStreamProfileList(SensorType.OB_SENSOR_DEPTH))
                    config.EnableStream(profiles.GetVideoStreamProfile(640, 400, Format.OB_FORMAT_Y16, 30));
                using (var profiles = pipeline.GetStreamProfileList(SensorType.OB_SENSOR_COLOR))
                    config.EnableStream(profiles.GetVideoStreamProfile(ColorWidth, ColorHeight, Format.OB_FORMAT_RGB, 30));
                // 깊이를 컬러 화면에 맞춘다. 하드웨어 정렬이 안 되면 소프트웨어 정렬.
                string alignNote;
                try { config.SetAlignMode(AlignMode.ALIGN_D2C_HW_MODE); pipeline.Start(config); alignNote = "D2C HW"; }
                catch (NativeException)
                {
                    config.SetAlignMode(AlignMode.ALIGN_D2C_SW_MODE);
                    pipeline.Start(config);
                    alignNote = "D2C SW";
                }
                started = true;

                var ci = pipeline.GetCameraParam().rgbIntrinsic;
                float csx = ci.width > 0 ? ColorWidth / (float)ci.width : 1f, csy = ci.height > 0 ? ColorHeight / (float)ci.height : 1f;
                colorFx = ci.fx * csx; colorFy = ci.fy * csy; colorCx = ci.cx * csx; colorCy = ci.cy * csy;

                connected = true;
                lastFailure = null;
                SetStatus($"연결됨 {sn} ({conn}, {alignNote})", true);

                float noFrameSeconds = 0f;
                while (running)
                {
                    // 설정창에서 이 플레이어의 장치를 바꾸면 다시 연다
                    // (시리얼 미지정으로 연 장치를 다른 플레이어가 쓰도록 설정되면 내놓고 다른 장치를 찾는다)
                    string nowWanted, nowOther;
                    lock (gate) { nowWanted = wantedSerial; nowOther = otherSerial; }
                    if (nowWanted != wanted && !(wanted.Length == 0 && nowWanted == sn)) { SetStatus("장치 설정 바뀜 - 다시 연결", true); break; }
                    if (wanted.Length == 0 && nowWanted.Length == 0 && nowOther == sn) { SetStatus("다른 플레이어 장치로 지정됨 - 다시 연결", true); break; }

                    using (var frames = pipeline.WaitForFrames(100))
                    {
                        if (frames == null)
                        {
                            noFrameSeconds += 0.1f;
                            if (noFrameSeconds > 3f) throw new Exception("3초 동안 프레임 없음 (장치가 빠졌는지 확인)");
                            continue;
                        }
                        noFrameSeconds = 0f;
                        using (var depthFrame = frames.GetDepthFrame())
                        using (var colorFrame = frames.GetColorFrame())
                        {
                            if (depthFrame == null || colorFrame == null) continue;
                            int fw = (int)depthFrame.GetWidth(), fh = (int)depthFrame.GetHeight();
                            int size = (int)depthFrame.GetDataSize();
                            if (raw == null || raw.Length != size) raw = new byte[size];
                            depthFrame.CopyData(ref raw);
                            float scale = depthFrame.GetValueScale();
                            if (mm == null || mm.Length != fw * fh) mm = new ushort[fw * fh];
                            for (int i = 0; i < fw * fh; i++) mm[i] = (ushort)((raw[i * 2] | (raw[i * 2 + 1] << 8)) * scale);

                            int cw = (int)colorFrame.GetWidth(), ch = (int)colorFrame.GetHeight();
                            int csize = (int)colorFrame.GetDataSize();
                            if (cw != ColorWidth || ch != ColorHeight || csize < cw * ch * 3) continue;
                            if (colorRaw == null || colorRaw.Length != csize) colorRaw = new byte[csize];
                            colorFrame.CopyData(ref colorRaw);
                            bool fx, fy;
                            lock (gate) { fx = flipX; fy = flipY; }
                            PublishColor(colorRaw, mm, fw, fh, fx, fy);
                        }
                    }
                }
            }
            catch (Exception e)
            {
                connected = false;
                string reason = e is NoDeviceException ? e.Message : $"오류: {e.Message}";
                SetStatus($"{reason} - {reconnect:0.#}초 뒤 다시 연결", reason != lastFailure, !(e is NoDeviceException));
                lastFailure = reason;
            }
            finally
            {
                bool wasStarted = started;
                if (started) { try { pipeline.Stop(); } catch (Exception e) { Debug.LogWarning($"[GeminiHand P{playerIndex + 1}] 정지 실패: {e.Message}"); } }
                config?.Dispose();
                pipeline?.Dispose();
                device?.Dispose();
                list?.Dispose();
                context?.Dispose();
                connected = false;
                if (wasStarted) Debug.Log($"[GeminiHand P{playerIndex + 1}] 장치 닫음");
            }

            if (running) SleepWhileRunning(reconnect);
        }
        SetStatus("멈춤", false);
    }

    // 컬러(RGB, 위 줄부터)와 정렬된 깊이를 텍스처 순서(아래 줄부터, 뒤집기 적용)로 바꿔 메인 스레드에 넘긴다
    private byte[] workColor;
    private ushort[] workAligned;
    private void PublishColor(byte[] rgb, ushort[] depthMm, int dw, int dh, bool fx, bool fy)
    {
        int n = ColorWidth * ColorHeight;
        if (workColor == null) workColor = new byte[n * 3];
        if (workAligned == null) workAligned = new ushort[n];
        bool sameSize = dw == ColorWidth && dh == ColorHeight;
        for (int y = 0; y < ColorHeight; y++)
        {
            int ty = fy ? y : ColorHeight - 1 - y;
            int dy = sameSize ? y : Mathf.Min(dh - 1, y * dh / ColorHeight);
            for (int x = 0; x < ColorWidth; x++)
            {
                int tx = fx ? ColorWidth - 1 - x : x;
                int src = y * ColorWidth + x, dst = ty * ColorWidth + tx;
                workColor[dst * 3] = rgb[src * 3];
                workColor[dst * 3 + 1] = rgb[src * 3 + 1];
                workColor[dst * 3 + 2] = rgb[src * 3 + 2];
                int dx = sameSize ? x : Mathf.Min(dw - 1, x * dw / ColorWidth);
                workAligned[dst] = depthMm[dy * dw + dx];
            }
        }
        lock (gate)
        {
            (sharedColor, workColor) = (workColor, sharedColor);
            (sharedAligned, workAligned) = (workAligned, sharedAligned);
            flipXNow = fx; flipYNow = fy;
            colorSerial++;
        }
    }

    private void SleepWhileRunning(float seconds)
    {
        int steps = Mathf.Max(1, (int)(seconds * 10));
        for (int i = 0; i < steps && running; i++) Thread.Sleep(100);
    }

    private class NoDeviceException : Exception
    {
        public NoDeviceException(string message) : base(message) { }
    }
}
