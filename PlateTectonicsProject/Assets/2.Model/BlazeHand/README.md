# BlazeHand (MediaPipe 손 인식 모델)

- `hand_detector.onnx` : 손 위치 찾기 (입력 192x192 RGB, 앵커 2016개 = `anchors.csv`)
- `hand_landmarks_detector.onnx` : 손 관절 21개 (입력 224x224 RGB)

출처
- 모델: Google MediaPipe Hand Landmarker, Unity 변환본 https://huggingface.co/unity/inference-engine-blaze-hand (Apache-2.0)
- 실행 예제: https://github.com/Unity-Technologies/inference-engine-samples/tree/main/BlazeDetectionSample/Hand (Unity Terms of Service)
- 실행에 Unity 패키지 `com.unity.sentis` 2.1.3 (Unity 2022.3) 이 필요하다. Unity 6 에서는 com.unity.ai.inference.

받은 날: 2026-12-09
