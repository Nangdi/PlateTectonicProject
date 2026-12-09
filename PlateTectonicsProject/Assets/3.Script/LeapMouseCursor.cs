using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using System.Runtime.InteropServices;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using System;
using TMPro;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.InputSystem.Controls;
using DG.Tweening;
using System.Runtime.CompilerServices; //import


public enum ActionState {
    Idle = 0,
    Select,
    playback,
    Off
}
public enum PlayerNum
{
    Player1,
    Player2
}


// 플레이어 커서. Gemini 버전: 손 입력을 Leap Motion 대신 Orbbec Gemini 2(GeminiHandTracker)에서 받는다.
// 씬과 다른 스크립트(SceneManager, Option, PlusButton, GuidePanel)가 이 이름을 참조해서 클래스 이름은 그대로 둔다.
//  - 커서 좌우 = 손의 좌우 위치, 커서 위아래 = 손 높이(카메라에서의 거리). 손 떨림은 One Euro 필터로 거른다.
//  - 클릭 = 편 손에서 주먹으로 바뀔 때 (예전에는 씬의 Leap HandPoseDetector "Select" 포즈가 SimulateMouseClick 을 불렀다)
//  - 두 손 동작(수렴/발산/위아래)은 예전 Leap 기준값(m)을 그대로 쓴다. Gemini 손바닥 위치도 같은 축의 m 단위.
public class LeapMouseCursor : MonoBehaviour
{


    [Tooltip("이 플레이어의 Gemini 2 손 인식 (Leap 의 LeapServiceProvider 를 대신함)")]
    public GeminiHandTracker handTracker;
    [Tooltip("주먹이 이 시간 이상 이어져야 클릭으로 본다 (순간 오인식 무시)")]
    public float fistHoldSeconds = 0.12f;
    public float OffTime =30f; //손이 인식되지않을때 OFF되기까지의 시간
    public float timer; //손이 인식되지 않을때의 타이머
    public ActionState actionState; //현재 플레이어의 상태
    public PlayerNum playerNum; //플레이어 번호
    public GameObject cursorObject; //모션에 따라 움직이는 플레이어의 커서
    private RectTransform cursorRect; //커서의 Rect
    public GraphicRaycaster raycaster; //커서가 UI를 감지하기 위한 ray
    private GameObject lastObject; //커서가 btn을 벗어났는지 알기위해 담아두는 마지막에 감지한 오브젝트
    public PlusButton lastbtn; //커서가 마지막으로 클릭한 버튼
    public GuidePanel gudie; //플레이어의 상태에 따라 안내문구가 달라지는 가이드판넬
    private float previousDistance; //움직이기전 두손의 거리
    private float previousYDistance; // 움직이기전 두손의 y좌표의 거리
    private float waitTime = 1.0f; //한손만 인식된 상태에서 두손이 인식될때 손이 중앙으로 갈 시간을 주는 유예시간
    private bool IsHandsInitialized; //유예시간이 지난후 바뀌는 bool값
    private Vector3 clickSCale = new Vector3(0.5f,0.5f,0.5f);
    //옵션창에서 커스텀 설정할 수 있게 해야하는 것들
    public float mouseSpeed= 0.5f;
    public float motionSensitivity = 0.025f;
    public float handHeight= 0.3f;
    public float handStability = 0.5f;
    Sequence clickSequence;
    public GameObject prefab;
    public RectTransform spawnPos;
    public Transform particlePool;
    private bool isTrigger;

    //손바닥쥐는 애니메이션 변수들
    public UnityEngine.UI.Image cursorImage;
    public Sprite palmSprite; // 손바닥 스프라이트
    public Sprite fistSprite; // 주먹 스프라이트
    private Tween currentTween; // 현재 진행 중인 트윈

    [Header("플레이어 색상")]
    [Tooltip("Assets/2.Model/Prefabs 의 Player1Color / player2Color 머티리얼. " +
             "비워두면 playerNum에 맞는 이름으로 자동으로 찾아 쓴다.")]
    [SerializeField]
    private Material playerColorMaterial;

    /// <summary>playerNum 순서대로의 머티리얼 이름(Assets/2.Model/Prefabs).</summary>
    private static readonly string[] PlayerColorMaterialNames = { "Player1Color", "player2Color" };

    private float cumulativeDistance = 0f;   // 누적된 거리
    private float cumulativeYDistance = 0f;  // 누적된 Y축 거리
    private float checkInterval = 0.1f;      // 매 0.1초마다 동작을 체크
    private float lastCheckTime = 0f;        // 마지막으로 체크한 시간
    private float motiondistance;

    // 주먹 클릭 상태
    private float fistTimer;
    private bool fistClicked;
    private readonly OneEuroFilter2 cursorFilter = new OneEuroFilter2();
    private readonly OneEuroFilter1 depthFilter = new OneEuroFilter1();
    // 멈춤 범위(데드존)를 적용한 뒤의 커서 위치
    private Vector2 stickyPosition;
    private bool hasSticky;

    // 두 손 동작 기준 거리 (m). 설정(gameData.json / ESC 설정창 Gemini 칸)의 cm 값을 쓴다.
    // 설정 매니저가 없으면 예전처럼 motionSensitivity 로 계산한다.
    private float HandsCloseM => DeviceSettingManager.instance != null ? DeviceSettingManager.instance.jsondata.handsCloseCm / 100f : 0.05f + 0.15f * motionSensitivity;
    private float HandsFarM => DeviceSettingManager.instance != null ? DeviceSettingManager.instance.jsondata.handsFarCm / 100f : 0.2f + 0.3f * motionSensitivity;
    private float HandsUpDownM => DeviceSettingManager.instance != null ? DeviceSettingManager.instance.jsondata.handsUpDownCm / 100f : 0.1f + 0.2f * motionSensitivity;

    /// <summary>지금 인식된 손 개수 (SceneManager 가 손이 들어왔는지 볼 때 쓴다).</summary>
    public int HandCount => handTracker != null && handTracker.IsConnected ? handTracker.HandCount : 0;
    void Start()
    {

        cursorRect = GetComponent<RectTransform>();
        cursorImage = GetComponent<UnityEngine.UI.Image>();
        ApplyPlayerColor();
        // playecursor 상태 초기화 : off상태시작
        UpdateCursorState(ActionState.Off);
        gameObject.SetActive(false);
        //clickSequence = DOTween.Sequence();

        //// Append: 순차적으로 실행 (첫 번째 애니메이션이 끝나고 두 번째가 실행됨)
        //clickSequence.Append(cursorObject.transform.DOScale(0.5f, 0.2f));  // 그 후에 1초 동안 스케일을 0.5로 줄임
        //clickSequence.Append(cursorObject.transform.DOScale(1, 0.2f));  // 그 후에 1초 동안 스케일을 0.5로 줄임


    }
    private void OnEnable()
    {
        timer = 0f;
        fistTimer = 0f;
        fistClicked = false;
        isTrigger = false;
        cursorFilter.Reset();
        depthFilter.Reset();
        hasSticky = false;
    }

    void Update()
    {
        // Gemini 2 에서 손 목록을 가져옴 (화면 왼쪽 손부터 정렬됨)
        IReadOnlyList<GeminiHand> hands = handTracker != null && handTracker.IsConnected ? handTracker.Hands : null;
        int handCount = hands != null ? hands.Count : 0;
        // 손이 감지되었는지 확인
        if (handCount > 0)
        {
            //손이감지됐을때 타이머 초기화
            timer = 0f;
            //오른손 우선추적 (두 손이면 화면 오른쪽 손)
            GeminiHand hand = handCount > 1 ? hands[1] : hands[0];
            //손위치와 게임씬의 mouseObject 매핑
            MapHandToCursor(hand);
            RaycastUI(hand);
            UpdateFistClick(hand);
           
            //버튼을 클릭하고 손두개가 인식되어 있을때
            if(actionState == ActionState.Select && handCount == 2)
            {

                if (IsHandsInitialized)
                {
                    StandbySimulation(hand, hands);
                }
                else
                {
                    if (!isTrigger)
                    {
                        isTrigger = true;
                        StartCoroutine(InitializeHands());
                    }
                }
            }
            else
            {
                IsHandsInitialized = false;
                    cursorImage.DOFade(1, 0);
                if (lastbtn != null && actionState == ActionState.Select)
                {
                    lastbtn.ReadySimulrator(false);
                }
            }

        }
        else
        {
            fistTimer = 0f;
            fistClicked = false;
            cursorFilter.Reset();
        depthFilter.Reset();
        hasSticky = false;
            //손이감지되지 않을시 일정시간이 흐른후 state를 Off로 바꿔서 모든 요소를 초기화한다.
            //켜놓은 패널 , 플레이어 가이드멘트 , 
            //인식됐을때 timer 초기화와 Active가 꺼졌을때 켜줄 Manager를 새로 만들어야 할거같음
            IsHandsInitialized = false;
            if (lastbtn != null && actionState == ActionState.Select)
            {
                lastbtn.ReadySimulrator(false);
                cursorImage.DOFade(1, 0);

            }
            else
            {
            

            }
            timer += Time.deltaTime;
            if (timer > OffTime)
            {
                if(actionState == ActionState.Select || actionState == ActionState.playback)
                {
                    lastbtn.SetExplanationUI(false);
                    lastbtn.videoUI.SetActive(false);
                    cursorImage.DOFade(1, 0);
                }

                UpdateCursorState(ActionState.Off);
                gameObject.SetActive(false);
            }


        }

    }
    private Vector3 UpdateCursorPosition(float Xpos , float Ypos) 
    {
        Vector3 tempVector3 = new Vector3(Xpos, Ypos , 0);
        return tempVector3;

    }
    // 손 위치 → 커서 위치. 설정창 값의 뜻은 Leap 버전과 같게 맞췄다.
    //  - mouseSpeed (0~1): 클수록 손을 조금만 움직여도 커서가 많이 움직임
    //  - handHeight (0~1): 클수록 손을 낮게 들어도 커서가 화면 가운데에 옴 (가운데 높이 = 400 - 400 x handHeight mm)
    //  - handStability (0~1): 클수록 커서 떨림을 강하게 거름 (대신 천천히 움직일 때 약간 늦음)
    // 떨림 보정 (ESC 설정창 Gemini 칸, gameData.json):
    //  - cursorHeightSmoothing: 손 높이(깊이) 값을 먼저 따로 거른다. 깊이는 손을 가만히 둬도 몇 mm 씩 흔들려 위아래 떨림의 주 원인이다.
    //  - cursorFastResponse: One Euro 필터의 beta. 높으면 흔들림까지 "움직임"으로 보고 덜 거르므로, 멈춰 있을 때 떨리면 낮춘다.
    //  - cursorDeadzonePercent: 커서가 이 범위 안에서만 흔들리면 그 자리에 둔다. 넘어서면 그만큼만 따라간다.
    private void MapHandToCursor(GeminiHand hand)
    {
        JsonData data = DeviceSettingManager.instance != null ? DeviceSettingManager.instance.jsondata : null;
        float heightSmoothing = data != null ? data.cursorHeightSmoothing : 0.5f;
        float fastResponse = data != null ? data.cursorFastResponse : 0.3f;
        float deadzonePercent = data != null ? data.cursorDeadzonePercent : 0.6f;
        float dt = Time.unscaledDeltaTime;

        // 커서가 움직일 수 있는 범위 = 커서가 놓인 부모(캔버스) 크기
        // (예전 Leap 코드는 Screen.width 를 썼는데, 캔버스 기준 해상도와 모니터 해상도가 다르면 일부만 움직였다)
        RectTransform area = cursorRect.parent as RectTransform;
        Vector2 size = area != null ? area.rect.size : new Vector2(Screen.width, Screen.height);

        // 좌우: 카메라 화면 좌우(0~1)를 가운데 기준으로 키운다
        float gainX = 0.8f + 1.2f * mouseSpeed;
        float mouseX = Mathf.Clamp((hand.viewport.x - 0.5f) * gainX * size.x, -size.x / 2f, size.x / 2f);

        // 위아래: 손 높이(mm). 거리를 못 읽은 프레임이면 위아래는 지금 자리를 유지한다
        float mouseY = hasSticky ? stickyPosition.y : cursorRect.anchoredPosition.y;
        if (hand.depthMm > 0f)
        {
            float depth = depthFilter.Filter(hand.depthMm, dt, Mathf.Lerp(3f, 0.3f, heightSmoothing), 0.003f);
            float centerMm = Mathf.Max(100f, 400f - 400f * handHeight);
            float halfRangeMm = 250f - 150f * mouseSpeed;
            mouseY = Mathf.Clamp((depth - centerMm) / halfRangeMm * (size.y / 2f), -size.y / 2f, size.y / 2f);
        }

        //마우스 손떨림때문에 One Euro 필터 사용 (멈춰 있으면 강하게, 빨리 움직이면 약하게 거름)
        // beta 는 화면 크기에 비례하는 속도에 곱해지므로 캔버스 폭으로 나눠 해상도와 상관없게 한다
        float minCutoff = Mathf.Lerp(2f, 0.2f, handStability);
        float beta = Mathf.Lerp(0.5f, 20f, fastResponse) / Mathf.Max(1f, size.x);
        Vector2 filtered = cursorFilter.Filter(UpdateCursorPosition(mouseX, mouseY), dt, minCutoff, beta);

        // 멈춤 범위: 작은 흔들림은 무시하고, 범위를 넘으면 넘은 만큼만 따라간다
        float deadzone = size.x * deadzonePercent / 100f;
        if (!hasSticky) { stickyPosition = filtered; hasSticky = true; }
        Vector2 diff = filtered - stickyPosition;
        if (diff.magnitude > deadzone) stickyPosition = filtered - diff.normalized * deadzone;
        cursorRect.anchoredPosition = stickyPosition;
    }

    // 편 손 → 주먹으로 바뀐 뒤 fistHoldSeconds 이어지면 한 번 클릭 (주먹을 풀어야 다시 클릭).
    // Leap 버전에서 HandPoseDetector(Select 포즈)가 부르던 SimulateMouseClick + ChangeToFist 를 그대로 부른다.
    private void UpdateFistClick(GeminiHand hand)
    {
        if (hand.isFist)
        {
            fistTimer += Time.unscaledDeltaTime;
            if (!fistClicked && fistTimer >= fistHoldSeconds)
            {
                fistClicked = true;
                SimulateMouseClick();
                ChangeToFist();
            }
        }
        else
        {
            fistTimer = 0f;
            fistClicked = false;
        }
    }

    private void RaycastUI(GeminiHand hand)
    {

        // Raycast를 위한 데이터 준비
        PointerEventData pointerEventData = new PointerEventData(EventSystem.current)
        {
            position = cursorRect.position
        };

        // 결과를 저장할 리스트 생성
        List<RaycastResult> results = new List<RaycastResult>();

        // Raycast 수행
        raycaster.Raycast(pointerEventData, results );

        if (results.Count > 0)
        {
            GameObject targetObject = results[0].gameObject;
            if(targetObject.name == "subBtn")
            {
                targetObject = targetObject.transform.parent.gameObject;
            }
            // PointerEnter 이벤트 발생
            if (lastObject != targetObject)
            {
                // 이전에 호버된 오브젝트가 있을 경우 PointerExit 이벤트 발생
                if (lastObject != null)
                {
                    ExecuteEvents.Execute(lastObject, pointerEventData, ExecuteEvents.pointerExitHandler);
                }

                // 새로운 오브젝트에 PointerEnter 이벤트 발생
                ExecuteEvents.Execute(targetObject, pointerEventData, ExecuteEvents.pointerEnterHandler);
                lastObject = targetObject; // 현재 호버된 오브젝트 업데이트
            }
          
        }
        else
        {
            // PointerExit 이벤트 발생
            if (lastObject != null)
            {
                ExecuteEvents.Execute(lastObject, pointerEventData, ExecuteEvents.pointerExitHandler);
                lastObject = null; // 호버된 오브젝트 초기화
            }
        }
       

  
    }
    public void SimulateMouseClick()
    {

        // 마우스 클릭을 시뮬레이션하기 위해 클릭 이벤트 생성
        PointerEventData pointerEventData = new PointerEventData(EventSystem.current);
        pointerEventData.position = cursorRect.position;
        pointerEventData.pointerClick = gameObject;


        // 클릭할 대상 오브젝트 감지
        List<RaycastResult> raycastResults = new List<RaycastResult>();
        raycaster.Raycast(pointerEventData, raycastResults);

        // + 버튼을 눌렀을때만. 시뮬레이션 버튼누를땐 따로 만들어야함
        GameObject clickedObject;
        if (raycastResults.Count > 0)
        {
          
            IsHandsInitialized = false;
            if (raycastResults[0].gameObject.name == "subBtn")
            {
                clickedObject = raycastResults[0].gameObject.transform.parent.gameObject;
            }
            else
            {
            clickedObject = raycastResults[0].gameObject;

            }
            // 감지된 버튼 가져오기
            //클릭이벤트 발생

            //+버튼을 눌럿을때와 시뮬레이션 버튼을 눌렀을때의 기능을 나눠야할거같음

            //누른 판넬 Rect AABB에 전달하기 , 판넬의 우선순위 전달하기
            ExecuteEvents.Execute(clickedObject, pointerEventData, ExecuteEvents.pointerClickHandler);
            if (lastbtn == null) return;
            if (playerNum == 0)
            {
                AABBCollisionResolve.Instance.rectTransform1 = lastbtn.ExplanationUI.GetComponent<RectTransform>();
            }
            else
            {
                AABBCollisionResolve.Instance.rectTransform2 = lastbtn.ExplanationUI.GetComponent<RectTransform>();
            }
           


        }
    }
    public void StandbySimulation(GeminiHand hand, IReadOnlyList<GeminiHand> hands)
    {
        // 두 손을 가져옴
        GeminiHand leftHand = hands[0];
        GeminiHand rightHand = hand;
        // 손 거리를 못 읽은 프레임은 건너뛴다 (높이 0 으로 계산되면 잘못 동작함)
        if (leftHand.depthMm <= 0f || rightHand.depthMm <= 0f) return;

        // 두 손바닥의 위치 (m, Leap 과 같은 축)
        Vector3 leftHandPosition = leftHand.palmPosition;
        Vector3 rightHandPosition = rightHand.palmPosition;

        // 두 손 사이의 거리 계산
        float currentDistance = Vector3.Distance(leftHandPosition, rightHandPosition);  // ZoomIn/ZoomOut
        float currentZDistance = Mathf.Abs(leftHandPosition.z - rightHandPosition.z);    // HandsMoveUpDown
        float currentYDistance = Mathf.Abs(leftHandPosition.y - rightHandPosition.y);  // ZoomIn/ZoomOut

        // motionSensitivity에 따른 거리 민감도 조정
        motiondistance = 0.01f + (0.03f * motionSensitivity);

        // 두 손의 거리 차이 계산 (현재 거리와 이전 거리의 차이)
        float distanceDelta = currentDistance - previousDistance;
        float ZDistanceDelta = currentZDistance - previousYDistance;

        // 거리 변화량을 누적
        //cumulativeDistance += Mathf.Abs(distanceDelta);
        //cumulativeYDistance += Mathf.Abs(yDistanceDelta);
        // 현재 시간을 기준으로 일정 시간 경과 시 동작을 체크
        if (Time.time - lastCheckTime >= checkInterval)
        {
            lastCheckTime = Time.time;

            switch (lastbtn.handAction)
            {
                case PlusButton.HandAction.ZoomOut: // 손이 가까워질 때 : 수렴
                    if (currentDistance < HandsCloseM)
                    {
                        Debug.Log($"수렴형 경계 : 손이 가까워짐 ({currentDistance * 100f:0}cm < {HandsCloseM * 100f:0}cm)");
                        SimulationPlay();
                        cumulativeDistance = 0f;  // 누적 거리 초기화
                    }
                    break;

                case PlusButton.HandAction.ZoomIn: // 손이 멀어질 때 : 발산 0.45
                    if (currentDistance > HandsFarM)
                    {
                        Debug.Log($"발산형 경계 : 손이 멀어짐 ({currentDistance * 100f:0}cm > {HandsFarM * 100f:0}cm)");
                        SimulationPlay();
                        cumulativeDistance = 0f;  // 누적 거리 초기화
                    }
                    break;

                case PlusButton.HandAction.HandsMoveUpDown:  // 손이 위아래로 멀어질 때 : 보존
                    if (currentZDistance > HandsUpDownM || currentYDistance > HandsUpDownM)
                    {
                        Debug.Log("보존형 경계 : 손이 위아래로 멀어짐 : " + (currentZDistance - previousYDistance));
                        SimulationPlay();
                        cumulativeYDistance = 0f;  // 누적 Y축 거리 초기화
                    }
                    break;
            }
        }

        // 현재 거리를 이전 거리로 업데이트
        previousDistance = currentDistance;
        previousYDistance = currentZDistance;
    }

    public void UpdateCursorState(ActionState state)
    {
        actionState = state;
        //gudie.UpdateGuideText();
    }

    IEnumerator InitializeHands()
    {
        yield return new WaitForSeconds(waitTime);  // 1초 대기

        // 유예 시간 뒤에도 두 손이 있어야 시작한다
        if (handTracker == null || handTracker.HandCount < 2 || actionState != ActionState.Select)
        {
            isTrigger = false;
            yield break;
        }

        // 두 손의 첫 번째 거리 계산 (유예 시간 후)
        Vector3 leftHandPosition = handTracker.Hands[0].palmPosition;
        Vector3 rightHandPosition = handTracker.Hands[1].palmPosition;
        previousDistance = Vector3.Distance(leftHandPosition, rightHandPosition);
        previousYDistance = Mathf.Abs(leftHandPosition.z - rightHandPosition.z);
        IsHandsInitialized = true;
        AudioManager.instance.Play("enterHand");
        lastbtn.ReadySimulrator(true);
        cursorImage.DOFade(0, 0);
        isTrigger = false;
    }
    //시뮬레이션 종료후 부르는 비디오판넬 
    public void SimulationPlay()
    {
        cursorImage.DOFade(1, 0 );
        UpdateCursorState(ActionState.playback);
        IsHandsInitialized = false;
        lastbtn.PlaySimulrator();
    }
    #region 플레이어 색상

    /// <summary>
    /// 커서 이미지 색을 플레이어 색상 머티리얼의 색으로 맞춘다.
    /// 알파는 DOFade가 다루는 값이므로 건드리지 않는다.
    /// </summary>
    public void ApplyPlayerColor()
    {
        if (cursorImage == null) return;

        Material source = ResolvePlayerColorMaterial();
        if (source == null)
        {
            Debug.LogWarning($"[LeapMouseCursor] {playerNum} 의 색상 머티리얼" +
                             $"('{GetPlayerColorMaterialName()}')을 찾지 못해 기존 색을 유지합니다. " +
                             "인스펙터의 Player Color Material에 직접 연결해 주세요.");
            return;
        }

        Color color = ReadMaterialColor(source);
        color.a = cursorImage.color.a;
        cursorImage.color = color;
    }

    private string GetPlayerColorMaterialName()
    {
        int index = Mathf.Clamp((int)playerNum, 0, PlayerColorMaterialNames.Length - 1);
        return PlayerColorMaterialNames[index];
    }

    /// <summary>
    /// 인스펙터에 연결된 머티리얼을 우선 쓰고, 없으면 playerNum에 맞는 이름으로 찾는다.
    /// (해당 머티리얼은 ButtonRoot 프리팹이 참조하고 있어 씬과 함께 로드된다.)
    /// </summary>
    private Material ResolvePlayerColorMaterial()
    {
        if (playerColorMaterial != null) return playerColorMaterial;

        string wanted = GetPlayerColorMaterialName();
        Material[] loaded = Resources.FindObjectsOfTypeAll<Material>();
        for (int i = 0; i < loaded.Length; i++)
        {
            if (loaded[i] != null && string.Equals(loaded[i].name, wanted, StringComparison.OrdinalIgnoreCase))
            {
                playerColorMaterial = loaded[i];
                return playerColorMaterial;
            }
        }
        return null;
    }

    /// <summary>
    /// 셰이더에 따라 색 프로퍼티 이름이 다를 수 있어 순서대로 확인한다.
    /// </summary>
    private static Color ReadMaterialColor(Material material)
    {
        if (material.HasProperty("_Color")) return material.GetColor("_Color");
        if (material.HasProperty("_BaseColor")) return material.GetColor("_BaseColor");
        return material.color;
    }

    #endregion

    public void ChangeToFist()
    {
        // 현재 트윈이 실행 중이면 취소
        if (currentTween != null && currentTween.IsActive())
        {
            currentTween.Kill(); // 진행 중인 트윈 취소
        }

        // 주먹으로 스프라이트 변경
        cursorImage.sprite = fistSprite;

        // 0.3초 후 손바닥으로 다시 변경하는 트윈 실행
        currentTween = DOVirtual.DelayedCall(0.3f, () =>
        {
            cursorImage.sprite = palmSprite;
        });
    }
    // One Euro 필터 (Casiez 2012). 손이 멈춰 있으면 강하게, 빨리 움직이면 약하게 걸러 떨림과 늦음을 함께 줄인다.
    private sealed class OneEuroFilter2
    {
        private bool has;
        private Vector2 x, dx;

        public void Reset() { has = false; }

        public Vector2 Filter(Vector2 value, float dt, float minCutoff, float beta)
        {
            if (!has || dt <= 0f) { has = true; x = value; dx = Vector2.zero; return x; }
            Vector2 rawDx = (value - x) / dt;
            dx = Vector2.Lerp(dx, rawDx, Alpha(1f, dt));
            float cutoff = minCutoff + beta * dx.magnitude;
            x = Vector2.Lerp(x, value, Alpha(cutoff, dt));
            return x;
        }

        private static float Alpha(float cutoff, float dt)
        {
            float tau = 1f / (2f * Mathf.PI * cutoff);
            return 1f / (1f + tau / dt);
        }
    }

    // 1차원 One Euro 필터 (손 높이 깊이 값용)
    private sealed class OneEuroFilter1
    {
        private bool has;
        private float x, dx;

        public void Reset() { has = false; }

        public float Filter(float value, float dt, float minCutoff, float beta)
        {
            if (!has || dt <= 0f) { has = true; x = value; dx = 0f; return x; }
            float rawDx = (value - x) / dt;
            dx = Mathf.Lerp(dx, rawDx, Alpha(1f, dt));
            float cutoff = minCutoff + beta * Mathf.Abs(dx);
            x = Mathf.Lerp(x, value, Alpha(cutoff, dt));
            return x;
        }

        private static float Alpha(float cutoff, float dt)
        {
            float tau = 1f / (2f * Mathf.PI * cutoff);
            return 1f / (1f + tau / dt);
        }
    }

    public void ParticleRing()
    {

    }
    IEnumerator SpawnParticle()
    {
        UpdateCursorState(ActionState.playback);
        IsHandsInitialized = false;
        lastbtn.unReadyImage.gameObject.SetActive(false); //준비되면꺼주기 안되면 키기
        Debug.Log(lastbtn.ReadyImage.activeSelf);
        lastbtn. ReadyImage.SetActive(false); //준비되면켜주기 안되면 끄기
        Debug.Log(lastbtn.ReadyImage.activeSelf);
        spawnPos = lastbtn.particlePos;
        for (int i = 0; i < 6; i++)
        {
            if (lastbtn.ReadyImage.activeSelf)
            {
                lastbtn.ReadyImage.SetActive(false); //준비되면켜주기 안되면 끄기
            }
            Debug.Log("파티클생성");
            // 프리팹을 지정된 위치에 생성
           GameObject Ob = Instantiate(prefab, spawnPos.position, Quaternion.identity);
            Ob.transform.SetParent(particlePool);

            // 0.5초 대기
            yield return new WaitForSeconds(0.2f);
        }
            yield return new WaitForSeconds(3f);
        SimulationPlay();
    }
}