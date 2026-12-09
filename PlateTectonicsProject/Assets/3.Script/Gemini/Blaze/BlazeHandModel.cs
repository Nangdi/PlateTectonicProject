using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Mathematics;
using Unity.Sentis;
using UnityEngine;

// MediaPipe 손 모델(BlazeHand)로 컬러 영상에서 손을 최대 maxHands 개 찾고 관절 21개를 구한다.
// Gemini2Test(Unity 6, Inference Engine)에서 시험한 코드를 Unity 2022.3 + Sentis 2.1 로 옮긴 것.
// Unity 2022 에는 Awaitable 이 없어 GPU 결과를 코루틴으로 기다린다 (ReadbackRequest → IsReadbackRequestDone).
// Unity 공식 예제는 손 1개만 찾으므로, 손 찾기 결과 전체를 읽어 점수 순으로 겹치는 상자를 빼고(NMS) 여러 개를 고른다.
//
// 관절 번호 (MediaPipe): 0 손목, 1~4 엄지, 5~8 검지, 9~12 중지, 13~16 약지, 17~20 새끼 (각 손가락 뿌리 → 끝)
public sealed class BlazeHandModel : IDisposable
{
    public const int NumKeypoints = 21;
    private const int NumAnchors = 2016;
    private const int DetectorSize = 192;
    private const int LandmarkerSize = 224;

    public sealed class Result
    {
        public float score;            // 손 찾기 점수 (0~1)
        public float presence;         // 관절 모델의 손 확신도 (0~1)
        public Vector2[] image = new Vector2[NumKeypoints];  // 영상 픽셀 좌표 (왼쪽 아래 0,0)
        public Vector3[] world = new Vector3[NumKeypoints];  // 손 기준 3D 좌표 (m)
    }

    private readonly float[,] anchors;
    private readonly Worker detector;
    private readonly Worker landmarker;
    private readonly Tensor<float> detectorInput;
    private readonly Tensor<float> landmarkerInput;
    private bool disposed;

    public BlazeHandModel(ModelAsset detectorAsset, ModelAsset landmarkerAsset, TextAsset anchorsCsv, BackendType backend = BackendType.GPUCompute)
    {
        anchors = BlazeUtils.LoadAnchors(anchorsCsv.text, NumAnchors);
        detector = new Worker(ModelLoader.Load(detectorAsset), backend);
        landmarker = new Worker(ModelLoader.Load(landmarkerAsset), backend);
        detectorInput = new Tensor<float>(new TensorShape(1, DetectorSize, DetectorSize, 3));
        landmarkerInput = new Tensor<float>(new TensorShape(1, LandmarkerSize, LandmarkerSize, 3));
    }

    private struct Candidate
    {
        public float score;
        public float2 center;   // 192 입력 기준
        public float size;
        public float2 kp0, kp2; // 손목, 중지 뿌리 (손 방향)
    }

    // GPU 결과가 준비될 때까지 기다렸다가 CPU 로 복사해 준다
    private static IEnumerator Readback(Tensor<float> output, Action<Tensor<float>> done)
    {
        output.ReadbackRequest();
        while (!output.IsReadbackRequestDone()) yield return null;
        done(output.ReadbackAndClone());
    }

    // texture 에서 손을 찾는다 (코루틴). 결과는 results 에 채운다 (점수 높은 순).
    public IEnumerator Detect(Texture texture, int maxHands, float scoreThreshold, float presenceThreshold, List<Result> results)
    {
        results.Clear();
        if (disposed) yield break;

        int size = Mathf.Max(texture.width, texture.height);
        float scale = size / (float)DetectorSize;
        var M = BlazeUtils.mul(BlazeUtils.TranslationMatrix(0.5f * (new Vector2(texture.width, texture.height) + new Vector2(-size, size))),
                               BlazeUtils.ScaleMatrix(new Vector2(scale, -scale)));
        BlazeUtils.SampleImageAffine(texture, detectorInput, M);
        detector.Schedule(detectorInput);

        Tensor<float> boxes = null, scores = null;
        yield return Readback(detector.PeekOutput(0) as Tensor<float>, t => boxes = t);
        yield return Readback(detector.PeekOutput(1) as Tensor<float>, t => scores = t);
        if (disposed) { boxes?.Dispose(); scores?.Dispose(); yield break; }

        // 점수 넘는 후보를 모아 점수 순으로 겹치는 것을 뺀다
        var candidates = new List<Candidate>();
        try
        {
            for (int i = 0; i < NumAnchors; i++)
            {
                float s = 1f / (1f + Mathf.Exp(-Mathf.Clamp(scores[0, i, 0], -100f, 100f)));
                if (s < scoreThreshold) continue;
                var anchor = DetectorSize * new float2(anchors[i, 0], anchors[i, 1]);
                candidates.Add(new Candidate
                {
                    score = s,
                    center = anchor + new float2(boxes[0, i, 0], boxes[0, i, 1]),
                    size = math.max(boxes[0, i, 2], boxes[0, i, 3]),
                    kp0 = anchor + new float2(boxes[0, i, 4], boxes[0, i, 5]),
                    kp2 = anchor + new float2(boxes[0, i, 8], boxes[0, i, 9]),
                });
            }
        }
        finally { boxes.Dispose(); scores.Dispose(); }

        candidates.Sort((a, b) => b.score.CompareTo(a.score));
        var picked = new List<Candidate>();
        foreach (var c in candidates)
        {
            bool overlap = false;
            foreach (var p in picked) if (IoU(c, p) > 0.3f) { overlap = true; break; }
            if (overlap) continue;
            picked.Add(c);
            if (picked.Count >= maxHands) break;
        }

        // 손마다 손 쪽으로 돌려 자른 영상을 관절 모델에 넣는다
        foreach (var c in picked)
        {
            var delta = c.kp2 - c.kp0;
            float len = math.length(delta);
            if (len < 1e-3f) continue;
            var up = delta / len;
            float rotation = 0.5f * Mathf.PI - math.atan2(delta.y, delta.x);
            var boxCenter = c.center + 0.5f * c.size * up;
            float boxSize = c.size * 2.6f;

            var origin = new float2(0.5f * LandmarkerSize, 0.5f * LandmarkerSize);
            float scale2 = boxSize / LandmarkerSize;
            var M2 = BlazeUtils.mul(M, BlazeUtils.mul(BlazeUtils.mul(BlazeUtils.mul(
                BlazeUtils.TranslationMatrix(boxCenter), BlazeUtils.ScaleMatrix(new float2(scale2, -scale2))),
                BlazeUtils.RotationMatrix(rotation)), BlazeUtils.TranslationMatrix(-origin)));
            if (disposed) yield break;
            BlazeUtils.SampleImageAffine(texture, landmarkerInput, M2);
            landmarker.Schedule(landmarkerInput);

            Tensor<float> landmarks = null, presence = null, world = null;
            yield return Readback(landmarker.PeekOutput("Identity") as Tensor<float>, t => landmarks = t);
            yield return Readback(landmarker.PeekOutput("Identity_1") as Tensor<float>, t => presence = t);
            yield return Readback(landmarker.PeekOutput("Identity_3") as Tensor<float>, t => world = t);
            try
            {
                if (disposed || presence[0] < presenceThreshold) continue;
                var r = new Result { score = c.score, presence = presence[0] };
                for (int k = 0; k < NumKeypoints; k++)
                {
                    var p = BlazeUtils.mul(M2, new float2(landmarks[3 * k], landmarks[3 * k + 1]));
                    r.image[k] = new Vector2(p.x, p.y);
                    r.world[k] = new Vector3(world[3 * k], world[3 * k + 1], world[3 * k + 2]);
                }
                results.Add(r);
            }
            finally { landmarks.Dispose(); presence.Dispose(); world.Dispose(); }
        }
    }

    private static float IoU(Candidate a, Candidate b)
    {
        float ha = a.size * 0.5f, hb = b.size * 0.5f;
        float ix = Mathf.Max(0f, Mathf.Min(a.center.x + ha, b.center.x + hb) - Mathf.Max(a.center.x - ha, b.center.x - hb));
        float iy = Mathf.Max(0f, Mathf.Min(a.center.y + ha, b.center.y + hb) - Mathf.Max(a.center.y - ha, b.center.y - hb));
        float inter = ix * iy;
        float union = a.size * a.size + b.size * b.size - inter;
        return union > 0f ? inter / union : 0f;
    }

    // 펴진 손가락 수 (3D 관절). 손가락 끝이 가운데 마디보다 손목에서 충분히 멀면 편 것으로 본다.
    // 엄지는 끝이 새끼 뿌리(17)에서 IP 마디(3)보다 멀면 편 것.
    public static int CountExtendedFingers(Vector3[] w)
    {
        int count = 0;
        if (Vector3.Distance(w[4], w[17]) > Vector3.Distance(w[3], w[17]) * 1.1f) count++;
        for (int f = 0; f < 4; f++)
        {
            int pip = 6 + f * 4, tip = 8 + f * 4;
            if (Vector3.Distance(w[tip], w[0]) > Vector3.Distance(w[pip], w[0]) * 1.15f) count++;
        }
        return count;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        detector?.Dispose();
        landmarker?.Dispose();
        detectorInput?.Dispose();
        landmarkerInput?.Dispose();
    }
}
