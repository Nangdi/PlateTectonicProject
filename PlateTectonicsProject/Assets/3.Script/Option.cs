using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class Option : MonoBehaviour
{
    [SerializeField]
    private LeapMouseCursor player1_cursor;

    [SerializeField]
    private LeapMouseCursor player2_cursor;

    [SerializeField]
    private Scrollbar motionSensitivityBar;
    [SerializeField]
    private Scrollbar handHeightBar;
    [SerializeField]
    private Scrollbar handStabilityBar;
    [SerializeField]
    private Scrollbar mouseSpeedBar;
    [SerializeField]
    private DeviceData[] deviceDatas;

    [Header("설정창")]
    [Tooltip("비워두면 첫 번째 자식을 설정창으로 사용한다.")]
    [SerializeField]
    private GameObject optionPanel;

    [Tooltip("설정창을 여닫는 키")]
    [SerializeField]
    private KeyCode toggleKey = KeyCode.Escape;

    [Tooltip("설정창이 열려 있을 때 설정을 저장하는 키")]
    [SerializeField]
    private KeyCode saveKey = KeyCode.S;

    [Header("저장 UI (비워두면 런타임에 자동 생성)")]
    [SerializeField]
    private Button saveButton;
    [SerializeField]
    private TMP_Text saveStatusText;

    [Tooltip("코드로 만든 텍스트에 쓸 한글 폰트. 비워두면 설정창 안의 한글 라벨에서 자동으로 찾아 쓴다.")]
    [SerializeField]
    private TMP_FontAsset koreanFont;

    [SerializeField]
    private DeviceSelector deviceSelector;

    private float statusClearTime;

    private void Awake()
    {
        if (optionPanel == null && transform.childCount > 0)
        {
            optionPanel = transform.GetChild(0).gameObject;
        }
        if (deviceSelector == null)
        {
            deviceSelector = GetComponent<DeviceSelector>();
        }

        EnsureSaveUI();
    }

    private void Start()
    {
        JsonData data = DeviceSettingManager.instance != null ? DeviceSettingManager.instance.jsondata : null;
        if (data == null)
        {
            Debug.LogError("[Option] DeviceSettingManager를 찾을 수 없어 설정값을 불러오지 못했습니다.");
        }
        else
        {
            player1_cursor.handHeight = player2_cursor.handHeight = handHeightBar.value = data.handHeight;
            player1_cursor.mouseSpeed = player2_cursor.mouseSpeed = mouseSpeedBar.value = data.mouseSpeed;
            player1_cursor.handStability = player2_cursor.handStability = handStabilityBar.value = data.handStability;
            player1_cursor.motionSensitivity = player2_cursor.motionSensitivity = motionSensitivityBar.value = data.motionSensitivity;
        }

        Cursor.visible = false; // 마우스 커서 숨김
        Cursor.lockState = CursorLockMode.Locked; // 커서를 화면 중앙에 고정
    }

    public void Update()
    {
        if (Input.GetKeyDown(toggleKey))
        {
            TogglePanel();
        }

        // 설정창이 열려 있을 때만 세이브 키가 동작한다.
        if (IsPanelOpen() && Input.GetKeyDown(saveKey))
        {
            SaveSettings();
        }

        if (statusClearTime > 0f && Time.unscaledTime > statusClearTime)
        {
            statusClearTime = 0f;
            if (saveStatusText != null) saveStatusText.text = "";
        }
    }

    public bool IsPanelOpen()
    {
        return optionPanel != null && optionPanel.activeSelf;
    }

    public void TogglePanel()
    {
        SetPanelOpen(!IsPanelOpen());
    }

    public void SetPanelOpen(bool open)
    {
        if (optionPanel == null) return;

        optionPanel.SetActive(open);

        if (open)
        {
            // 창을 열 때마다 연결된 디바이스를 다시 훑는다(예전엔 Space 키로 수동 갱신).
            if (deviceSelector != null) deviceSelector.RefreshDevices();
            ShowStatus($"{saveKey} 키 또는 저장 버튼으로 저장", false, 4f);
        }
    }

    /// <summary>
    /// 세이브 버튼 / 세이브 키에서 호출한다. 현재 UI 값을 설정에 반영하고 파일로 저장한다.
    /// </summary>
    public void SaveSettings()
    {
        if (DeviceSettingManager.instance == null)
        {
            Debug.LogError("[Option] DeviceSettingManager 인스턴스가 없어 저장할 수 없습니다.");
            ShowStatus("저장 실패: 설정 매니저 없음", true, 4f);
            return;
        }

        SyncBarsToData();

        bool ok = DeviceSettingManager.instance.SaveData();
        ShowStatus(ok ? "저장되었습니다" : DeviceSettingManager.instance.LastSaveMessage, !ok, 3f);
    }

    /// <summary>
    /// 스크롤바 값을 저장 데이터에 반영한다(파일 쓰기는 하지 않음).
    /// </summary>
    private void SyncBarsToData()
    {
        JsonData data = DeviceSettingManager.instance.jsondata;
        if (data == null) return;

        if (handHeightBar != null) data.handHeight = handHeightBar.value;
        if (motionSensitivityBar != null) data.motionSensitivity = motionSensitivityBar.value;
        if (handStabilityBar != null) data.handStability = handStabilityBar.value;
        if (mouseSpeedBar != null) data.mouseSpeed = mouseSpeedBar.value;
    }

    private void ShowStatus(string message, bool isError, float duration)
    {
        if (saveStatusText == null) return;

        saveStatusText.text = message;
        saveStatusText.color = isError ? new Color(1f, 0.45f, 0.45f) : new Color(0.7f, 1f, 0.7f);
        statusClearTime = Time.unscaledTime + duration;
    }

    public void SetHandHeight()
    {
        player1_cursor.handHeight = player2_cursor.handHeight = handHeightBar.value;
    }
    public void SetMouseSpeed()
    {
        player1_cursor.mouseSpeed = player2_cursor.mouseSpeed = mouseSpeedBar.value;
    }
    public void SetHandStability()
    {
        player1_cursor.handStability = player2_cursor.handStability = handStabilityBar.value;
    }
    public void SetMotionSensitivity()
    {
        player1_cursor.motionSensitivity = player2_cursor.motionSensitivity = motionSensitivityBar.value;
    }

    private void OnDisable()
    {
        // 저장은 세이브 버튼/키로만 한다. 여기서는 메모리 값만 최신으로 맞춰둔다.
        if (DeviceSettingManager.instance == null) return;
        SyncBarsToData();
    }

    #region 저장 UI 자동 생성

    /// <summary>
    /// 인스펙터에 세이브 버튼이 연결되어 있지 않으면 설정창 안에 직접 만들어 붙인다.
    /// (연결되어 있으면 onClick만 등록하고 아무것도 만들지 않는다.)
    /// </summary>
    private void EnsureSaveUI()
    {
        // 코드로 넣는 문구가 한글이므로 폰트를 먼저 확보한다.
        koreanFont = KoreanFontResolver.Resolve(koreanFont, optionPanel);

        if (saveButton != null)
        {
            saveButton.onClick.RemoveListener(SaveSettings);
            saveButton.onClick.AddListener(SaveSettings);
        }
        else if (optionPanel != null)
        {
            saveButton = CreateSaveButton(optionPanel.transform as RectTransform);
        }

        if (saveStatusText == null && optionPanel != null)
        {
            saveStatusText = CreateStatusText(optionPanel.transform as RectTransform);
        }

        // 인스펙터로 직접 연결한 UI라도 한글이 안 되는 폰트면 교체해 준다.
        KoreanFontResolver.ApplyIfNeeded(saveStatusText, koreanFont);
        if (saveButton != null)
        {
            KoreanFontResolver.ApplyIfNeeded(saveButton.GetComponentInChildren<TMP_Text>(true), koreanFont);
        }
    }

    private Button CreateSaveButton(RectTransform parent)
    {
        if (parent == null) return null;

        GameObject go = new GameObject("SaveButton", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        RectTransform rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1f, 0f);
        rect.anchoredPosition = new Vector2(-24f, 24f);
        rect.sizeDelta = new Vector2(170f, 56f);

        Image image = go.GetComponent<Image>();
        image.color = new Color(0.22f, 0.52f, 0.85f, 1f);

        GameObject labelGo = new GameObject("Text", typeof(RectTransform));
        RectTransform labelRect = (RectTransform)labelGo.transform;
        labelRect.SetParent(rect, false);
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.offsetMin = Vector2.zero;
        labelRect.offsetMax = Vector2.zero;

        TextMeshProUGUI label = labelGo.AddComponent<TextMeshProUGUI>();
        if (koreanFont != null) label.font = koreanFont;
        label.text = $"저장 ({saveKey})";
        label.fontSize = 26f;
        label.color = Color.white;
        label.alignment = TextAlignmentOptions.Center;
        label.raycastTarget = false;

        Button button = go.GetComponent<Button>();
        button.targetGraphic = image;
        button.onClick.AddListener(SaveSettings);

        return button;
    }

    private TMP_Text CreateStatusText(RectTransform parent)
    {
        if (parent == null) return null;

        GameObject go = new GameObject("SaveStatusText", typeof(RectTransform));
        RectTransform rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 0f);
        rect.anchoredPosition = new Vector2(24f, 24f);
        rect.sizeDelta = new Vector2(380f, 56f);

        TextMeshProUGUI text = go.AddComponent<TextMeshProUGUI>();
        if (koreanFont != null) text.font = koreanFont;
        text.text = "";
        text.fontSize = 22f;
        text.alignment = TextAlignmentOptions.Left;
        text.raycastTarget = false;

        return text;
    }

    #endregion
}
