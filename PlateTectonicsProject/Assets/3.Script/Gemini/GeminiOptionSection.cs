using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// ESC 설정창 옆에 붙는 Gemini 2 손 인식 칸 (설정 + 장치 확인).
//  - 위: 장치 상태 (P1/P2 연결·프레임·손 개수·손가락·거리) 와 카메라 미리보기 (관절 그림, 초록 = 편 손, 빨강 = 주먹)
//  - 아래: 손 인식 점수, 주먹 손가락 수, 커서 떨림 보정(멈춤 범위·높이 떨림·빠른 움직임 반응),
//          두 손 동작 거리(가까워짐·멀어짐·위아래), 좌우·위아래 뒤집기
// 값은 바꾸는 즉시 DeviceSettingManager.jsondata 에 들어가 바로 반영되고, 파일 저장은 설정창의 저장 버튼 / S 키로 한다
// (이 프로젝트의 다른 설정과 같은 방식).
// UI 는 처음 열릴 때 코드로 만든다 (Option 의 저장 버튼과 같은 방식). 설정창(Panel)의 자식으로 붙어 같이 열리고 닫힌다.
public class GeminiOptionSection : MonoBehaviour
{
    [Tooltip("이 칸을 붙일 설정창 패널. 비우면 Option 의 첫 자식")]
    [SerializeField] private RectTransform optionPanel;
    [Tooltip("설정창 패널 오른쪽에서 띄울 거리")]
    [SerializeField] private float gap = 24f;

    private TMP_FontAsset font;
    private RectTransform root;
    private TMP_Text statusText;
    private RawImage preview;
    private Slider scoreSlider, fistSlider, closeSlider, farSlider, upDownSlider, deadzoneSlider, heightSmoothSlider, fastSlider;
    private TMP_Text scoreValue, fistValue, closeValue, farValue, upDownValue, deadzoneValue, heightSmoothValue, fastValue;
    private Toggle flipXToggle, flipYToggle;
    private bool syncing;
    private float statusTimer;

    private void Awake()
    {
        if (optionPanel == null && transform.childCount > 0) optionPanel = transform.GetChild(0) as RectTransform;
    }

    private void Update()
    {
        bool open = optionPanel != null && optionPanel.gameObject.activeInHierarchy;
        GeminiHandTracker p1 = Tracker(0), p2 = Tracker(1);
        if (p1 != null) p1.MakePreview = open;
        if (p2 != null) p2.MakePreview = open;
        if (!open) return;

        if (root == null) Build();
        if (root == null) return;
        FitToScreen();

        statusTimer -= Time.unscaledDeltaTime;
        if (statusTimer <= 0f)
        {
            statusTimer = 0.2f;
            var sb = new StringBuilder();
            AppendStatus(sb, 0, p1);
            AppendStatus(sb, 1, p2);
            statusText.text = sb.ToString();
        }
        // 미리보기: 연결된 쪽 (P1 우선)
        GeminiHandTracker shown = p1 != null && p1.IsConnected ? p1 : (p2 != null && p2.IsConnected ? p2 : null);
        preview.texture = shown != null ? shown.Preview : null;
        preview.color = preview.texture != null ? Color.white : new Color(0.1f, 0.1f, 0.1f, 1f);
    }

    private static GeminiHandTracker Tracker(int index)
    {
        return DeviceSettingManager.instance != null ? DeviceSettingManager.instance.GetTracker(index) : null;
    }

    private static void AppendStatus(StringBuilder sb, int index, GeminiHandTracker t)
    {
        sb.Append($"<b>P{index + 1}</b>  ");
        if (t == null) { sb.AppendLine("트래커 없음"); return; }
        sb.AppendLine(t.Status);
        if (!t.IsConnected) return;
        sb.Append($"     {t.Fps:0}fps  손 {t.HandCount}개");
        for (int i = 0; i < t.Hands.Count; i++)
        {
            GeminiHand h = t.Hands[i];
            sb.Append($"  | {(h.isFist ? "주먹" : "편 손")} 손가락 {h.fingers}  {(h.depthMm > 0 ? $"{h.depthMm:0}mm" : "거리 없음")}");
        }
        sb.AppendLine();
        // 두 손 사이 거리 (두 손 동작 기준을 맞출 때 본다)
        if (t.Hands.Count >= 2 && t.Hands[0].depthMm > 0f && t.Hands[1].depthMm > 0f)
        {
            Vector3 a = t.Hands[0].palmPosition, b = t.Hands[1].palmPosition;
            sb.AppendLine($"     두 손 거리 {Vector3.Distance(a, b) * 100f:0}cm  (높이 차 {Mathf.Abs(a.y - b.y) * 100f:0}cm, 앞뒤 차 {Mathf.Abs(a.z - b.z) * 100f:0}cm)");
        }
    }

    // 화면 비율이 달라도 칸이 화면 밖으로 나가지 않게 줄인다 (설정창 오른쪽 남은 폭에 맞춤)
    private readonly Vector3[] corners = new Vector3[4];
    private void FitToScreen()
    {
        var canvas = root.GetComponentInParent<Canvas>();
        if (canvas == null) return;
        var canvasRect = (RectTransform)canvas.rootCanvas.transform;
        canvasRect.GetWorldCorners(corners);
        float screenRight = corners[2].x, screenTop = corners[1].y, screenBottom = corners[0].y;
        optionPanel.GetWorldCorners(corners);
        float panelRight = corners[2].x;
        // 칸 원래 크기 (scale 1) 의 월드 폭·높이
        float unit = optionPanel.lossyScale.x;
        float wantW = (gap + root.sizeDelta.x) * unit, wantH = root.sizeDelta.y * unit;
        float availW = screenRight - panelRight - 8f * unit, availH = (screenTop - screenBottom) * 0.95f;
        float s = Mathf.Clamp(Mathf.Min(availW / wantW, availH / wantH), 0.3f, 1f);
        if (Mathf.Abs(root.localScale.x - s) > 0.001f) root.localScale = new Vector3(s, s, 1f);
        root.anchoredPosition = new Vector2(gap * s, 0f);
    }

    // ── 설정 ──

    private void LoadValues()
    {
        JsonData d = DeviceSettingManager.instance != null ? DeviceSettingManager.instance.jsondata : null;
        if (d == null) return;
        syncing = true;
        scoreSlider.value = d.geminiModelScore;
        fistSlider.value = d.geminiFistMaxFingers;
        deadzoneSlider.value = d.cursorDeadzonePercent;
        heightSmoothSlider.value = d.cursorHeightSmoothing;
        fastSlider.value = d.cursorFastResponse;
        closeSlider.value = d.handsCloseCm;
        farSlider.value = d.handsFarCm;
        upDownSlider.value = d.handsUpDownCm;
        flipXToggle.isOn = d.geminiFlipX;
        flipYToggle.isOn = d.geminiFlipY;
        syncing = false;
        ShowValues();
    }

    private void OnValuesChanged()
    {
        ShowValues();
        if (syncing) return;
        JsonData d = DeviceSettingManager.instance != null ? DeviceSettingManager.instance.jsondata : null;
        if (d == null) return;
        d.geminiModelScore = scoreSlider.value;
        d.geminiFistMaxFingers = Mathf.RoundToInt(fistSlider.value);
        d.cursorDeadzonePercent = deadzoneSlider.value;
        d.cursorHeightSmoothing = heightSmoothSlider.value;
        d.cursorFastResponse = fastSlider.value;
        d.handsCloseCm = closeSlider.value;
        d.handsFarCm = farSlider.value;
        d.handsUpDownCm = upDownSlider.value;
        d.geminiFlipX = flipXToggle.isOn;
        d.geminiFlipY = flipYToggle.isOn;
    }

    private void ShowValues()
    {
        scoreValue.text = scoreSlider.value.ToString("0.00");
        fistValue.text = $"{Mathf.RoundToInt(fistSlider.value)}개 이하";
        deadzoneValue.text = deadzoneSlider.value <= 0.001f ? "끔" : $"{deadzoneSlider.value:0.0}%";
        heightSmoothValue.text = $"{heightSmoothSlider.value * 100f:0}%";
        fastValue.text = $"{fastSlider.value * 100f:0}%";
        closeValue.text = $"{closeSlider.value:0}cm 이하";
        farValue.text = $"{farSlider.value:0}cm 이상";
        upDownValue.text = $"{upDownSlider.value:0}cm 이상";
    }

    // ── UI 만들기 ──

    private void Build()
    {
        if (optionPanel == null) return;
        font = KoreanFontResolver.Resolve(null, optionPanel.gameObject);

        root = new GameObject("GeminiSection", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image)).GetComponent<RectTransform>();
        root.SetParent(optionPanel, false);
        root.anchorMin = root.anchorMax = new Vector2(1f, 0.5f);
        root.pivot = new Vector2(0f, 0.5f);
        root.anchoredPosition = new Vector2(gap, 0f);
        root.sizeDelta = new Vector2(700f, 1090f);
        root.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.85f);

        float y = -20f;
        Label("Gemini 2 손 인식", 30f, new Vector2(20f, y), new Vector2(660f, 40f), FontStyles.Bold); y -= 50f;

        // 카메라 미리보기 (16:9)
        preview = new GameObject("Preview", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage)).GetComponent<RawImage>();
        Place(preview.rectTransform, new Vector2(20f, y), new Vector2(660f, 371f));
        preview.raycastTarget = false;
        y -= 381f;

        statusText = Label("", 18f, new Vector2(20f, y), new Vector2(660f, 130f), FontStyles.Normal);
        statusText.richText = true;
        y -= 138f;

        scoreSlider = SliderRow("손 인식 점수 (높이면 오인식↓ 놓침↑)", 0.2f, 0.9f, false, y, out scoreValue); y -= 52f;
        fistSlider = SliderRow("주먹 판정 (편 손가락 수)", 0f, 3f, true, y, out fistValue); y -= 52f;
        deadzoneSlider = SliderRow("커서 멈춤 범위 (작은 떨림 무시)", 0f, 3f, false, y, out deadzoneValue); y -= 52f;
        heightSmoothSlider = SliderRow("높이(위아래) 떨림 보정", 0f, 1f, false, y, out heightSmoothValue); y -= 52f;
        fastSlider = SliderRow("빠른 움직임 반응 (낮추면 덜 떨림)", 0f, 1f, false, y, out fastValue); y -= 52f;
        closeSlider = SliderRow("수렴형: 두 손이 가까워짐", 3f, 40f, true, y, out closeValue); y -= 52f;
        farSlider = SliderRow("발산형: 두 손이 멀어짐", 10f, 100f, true, y, out farValue); y -= 52f;
        upDownSlider = SliderRow("보존형: 두 손 위아래 차이", 3f, 60f, true, y, out upDownValue); y -= 52f;
        flipXToggle = ToggleRow("좌우 뒤집기", new Vector2(20f, y));
        flipYToggle = ToggleRow("위아래 뒤집기", new Vector2(300f, y));
        y -= 44f;
        Label("바꾼 값은 바로 적용, 파일 저장은 저장 버튼 / S 키", 16f, new Vector2(20f, y), new Vector2(660f, 30f), FontStyles.Italic).color = new Color(0.75f, 0.75f, 0.75f);

        LoadValues();
    }

    private void Place(RectTransform r, Vector2 topLeft, Vector2 size)
    {
        r.SetParent(root, false);
        r.anchorMin = r.anchorMax = r.pivot = new Vector2(0f, 1f);
        r.anchoredPosition = topLeft;
        r.sizeDelta = size;
    }

    private TMP_Text Label(string text, float size, Vector2 topLeft, Vector2 box, FontStyles style)
    {
        var t = new GameObject("Text", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
        Place(t.rectTransform, topLeft, box);
        if (font != null) t.font = font;
        t.text = text;
        t.fontSize = size;
        t.fontStyle = style;
        t.color = Color.white;
        t.alignment = TextAlignmentOptions.TopLeft;
        t.raycastTarget = false;
        return t;
    }

    private Slider SliderRow(string title, float min, float max, bool whole, float y, out TMP_Text value)
    {
        Label(title, 20f, new Vector2(20f, y), new Vector2(300f, 40f), FontStyles.Normal);
        var go = DefaultControls.CreateSlider(new DefaultControls.Resources());
        var s = go.GetComponent<Slider>();
        Place((RectTransform)go.transform, new Vector2(330f, y - 10f), new Vector2(230f, 20f));
        s.minValue = min; s.maxValue = max; s.wholeNumbers = whole;
        s.onValueChanged.AddListener(_ => OnValuesChanged());
        value = Label("", 20f, new Vector2(575f, y), new Vector2(110f, 40f), FontStyles.Normal);
        return s;
    }

    private Toggle ToggleRow(string title, Vector2 topLeft)
    {
        var go = DefaultControls.CreateToggle(new DefaultControls.Resources());
        var t = go.GetComponent<Toggle>();
        Place((RectTransform)go.transform, topLeft, new Vector2(260f, 36f));
        // 기본 토글의 Text 대신 한글 TMP 라벨
        var oldLabel = go.GetComponentInChildren<Text>(true);
        if (oldLabel != null) Destroy(oldLabel.gameObject);
        var bg = go.transform.Find("Background") as RectTransform;
        if (bg != null) { bg.sizeDelta = new Vector2(30f, 30f); bg.anchoredPosition = new Vector2(15f, -18f); }
        var label = Label(title, 20f, Vector2.zero, new Vector2(210f, 36f), FontStyles.Normal);
        label.rectTransform.SetParent(go.transform, false);
        label.rectTransform.anchoredPosition = new Vector2(44f, -4f);
        t.onValueChanged.AddListener(_ => OnValuesChanged());
        return t;
    }
}
