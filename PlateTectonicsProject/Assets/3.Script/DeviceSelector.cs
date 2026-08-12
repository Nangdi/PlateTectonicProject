using Leap;
using System;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;

public class DeviceSelector : MonoBehaviour
{
    /// <summary>드롭다운 0번에 항상 들어가는 "디바이스 미지정" 항목.</summary>
    public const string NoneLabel = "없음";

    public LeapServiceProvider[] provider = new LeapServiceProvider[2];
    [SerializeField]
    private TMP_Dropdown[] playerDevice = new TMP_Dropdown[2];
    [SerializeField]
    private DeviceList devices = new DeviceList();

    [Header("현재 인식중인 프로바이더 정보를 표시할 텍스트(선택)")]
    [SerializeField]
    private TMP_Text providerStatusText;

    [Tooltip("드롭다운에 '없음' 등 한글을 표시할 폰트. 비워두면 같은 UI 안에서 자동으로 찾아 쓴다.")]
    [SerializeField]
    private TMP_FontAsset koreanFont;

    /// <summary>드롭다운 항목 인덱스와 1:1로 대응하는 시리얼 목록. 0번은 항상 "없음"(빈 문자열).</summary>
    private readonly List<string> serialNumbers = new List<string>();

    [SerializeField]
    private DeviceData[] deviceDatas = new DeviceData[2];

    /// <summary>드롭다운을 코드로 갱신하는 동안 onValueChanged 콜백을 무시하기 위한 플래그.</summary>
    private bool isRefreshing;

    /// <summary>
    /// 연결된 디바이스를 다시 훑고 드롭다운과 상태 표시를 갱신한다.
    /// 설정창을 열 때 Option에서 호출한다.
    /// 씬 로드 시점에 자동으로 부르지 않는 이유: GetLeapController()가 컨트롤러를 조기에 생성해
    /// DeviceSettingManager가 시리얼을 적용하기 전에 엉뚱한 디바이스에 붙을 수 있기 때문이다.
    /// </summary>
    public void RefreshDevices()
    {
        EnsureKoreanFont();
        CollectSerialNumbers();
        RebuildDropdowns();
        UpdateProviderStatusText();
    }

    /// <summary>
    /// 드롭다운 기본 폰트(LiberationSans SDF)는 한글이 없어 "없음"이 깨진다.
    /// 같은 UI 안에서 한글이 되는 폰트를 찾아 caption/item 텍스트에 적용한다.
    /// </summary>
    private void EnsureKoreanFont()
    {
        koreanFont = KoreanFontResolver.Resolve(koreanFont, gameObject);
        if (koreanFont == null) return;

        for (int p = 0; p < playerDevice.Length; p++)
        {
            TMP_Dropdown dropdown = playerDevice[p];
            if (dropdown == null) continue;

            KoreanFontResolver.ApplyIfNeeded(dropdown.captionText, koreanFont);
            KoreanFontResolver.ApplyIfNeeded(dropdown.itemText, koreanFont);
        }

        KoreanFontResolver.ApplyIfNeeded(providerStatusText, koreanFont);
    }

    /// <summary>
    /// 두 프로바이더가 보고하는 디바이스를 모두 합쳐 시리얼 목록을 만든다.
    /// </summary>
    private void CollectSerialNumbers()
    {
        serialNumbers.Clear();
        serialNumbers.Add(DeviceSettingManager.NoDevice); // index 0 == "없음"

        for (int p = 0; p < provider.Length; p++)
        {
            AppendDevicesOf(provider[p]);
        }

        // 저장된 시리얼이 현재 목록에 없어도(디바이스를 뽑아둔 경우) 선택 상태를 잃지 않도록 남겨둔다.
        AppendSavedSerialIfMissing(0);
        AppendSavedSerialIfMissing(1);

        if (serialNumbers.Count <= 1)
        {
            Debug.Log("[DeviceSelector] 연결된 디바이스가 존재하지 않습니다.");
        }
    }

    private void AppendDevicesOf(LeapServiceProvider playerProvider)
    {
        if (playerProvider == null) return;

        try
        {
            Controller controller = playerProvider.GetLeapController();
            if (controller == null) return;

            devices = controller.Devices;
            if (devices == null) return;

            for (int i = 0; i < devices.Count; i++)
            {
                Device device = devices[i];
                if (device == null) continue;

                string serial = (device.SerialNumber ?? "").Trim();
                if (string.IsNullOrEmpty(serial)) continue;
                if (serialNumbers.Contains(serial)) continue;

                serialNumbers.Add(serial);
                Debug.Log("[DeviceSelector] Device Serial Number: " + serial);
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[DeviceSelector] 디바이스 목록 조회 실패: " + e.Message);
        }
    }

    private void AppendSavedSerialIfMissing(int playerIndex)
    {
        if (DeviceSettingManager.instance == null) return;

        string saved = (DeviceSettingManager.instance.GetSerial(playerIndex) ?? "").Trim();
        if (string.IsNullOrEmpty(saved)) return;
        if (serialNumbers.Contains(saved)) return;

        serialNumbers.Add(saved);
    }

    private void RebuildDropdowns()
    {
        for (int p = 0; p < playerDevice.Length; p++)
        {
            RebuildDropdown(p);
        }
    }

    private void RebuildDropdown(int playerIndex)
    {
        TMP_Dropdown dropdown = playerDevice[playerIndex];
        if (dropdown == null) return;

        isRefreshing = true;
        try
        {
            dropdown.ClearOptions();
            dropdown.AddOptions(BuildOptionLabels());

            int selected = IndexOfSerial(GetSavedSerial(playerIndex));
            // 콜백을 다시 태우지 않고 표시 상태만 맞춘다.
            dropdown.SetValueWithoutNotify(selected);
            dropdown.RefreshShownValue();
        }
        finally
        {
            isRefreshing = false;
        }
    }

    /// <summary>
    /// 드롭다운에 보여줄 라벨을 만든다. 현재 프로바이더가 실제로 물고 있는 디바이스에는 표식을 붙인다.
    /// </summary>
    private List<string> BuildOptionLabels()
    {
        string p1Current = GetCurrentDeviceSerial(0);
        string p2Current = GetCurrentDeviceSerial(1);

        List<string> labels = new List<string>(serialNumbers.Count);
        for (int i = 0; i < serialNumbers.Count; i++)
        {
            string serial = serialNumbers[i];

            if (string.IsNullOrEmpty(serial))
            {
                labels.Add(NoneLabel);
                continue;
            }

            StringBuilder sb = new StringBuilder(serial);
            if (serial == p1Current && serial == p2Current) sb.Append("  [P1·P2 인식중]");
            else if (serial == p1Current) sb.Append("  [P1 인식중]");
            else if (serial == p2Current) sb.Append("  [P2 인식중]");
            else if (!IsConnected(serial)) sb.Append("  [연결 안됨]");

            labels.Add(sb.ToString());
        }
        return labels;
    }

    private bool IsConnected(string serial)
    {
        if (devices == null) return false;
        for (int i = 0; i < devices.Count; i++)
        {
            Device device = devices[i];
            if (device != null && (device.SerialNumber ?? "").Trim() == serial) return true;
        }
        return false;
    }

    private string GetCurrentDeviceSerial(int playerIndex)
    {
        if (DeviceSettingManager.instance != null)
        {
            return (DeviceSettingManager.instance.GetCurrentDeviceSerial(playerIndex) ?? "").Trim();
        }

        if (playerIndex < provider.Length && provider[playerIndex] != null)
        {
            try
            {
                Device device = provider[playerIndex].CurrentDevice;
                return device != null ? (device.SerialNumber ?? "").Trim() : "";
            }
            catch (Exception) { /* 아직 컨트롤러가 없을 수 있다 */ }
        }
        return "";
    }

    private string GetSavedSerial(int playerIndex)
    {
        if (DeviceSettingManager.instance != null)
        {
            return (DeviceSettingManager.instance.GetSerial(playerIndex) ?? "").Trim();
        }
        if (playerIndex < provider.Length && provider[playerIndex] != null)
        {
            return (provider[playerIndex].SpecificSerialNumber ?? "").Trim();
        }
        return "";
    }

    private int IndexOfSerial(string serial)
    {
        if (string.IsNullOrEmpty(serial)) return 0; // "없음"
        int index = serialNumbers.IndexOf(serial);
        return index < 0 ? 0 : index;
    }

    /// <summary>
    /// 드롭다운 OnValueChanged에서 호출된다(인스펙터 연결 유지).
    /// 메모리상의 설정만 바꾸며, 파일 저장은 세이브 버튼/키가 담당한다.
    /// </summary>
    public void AssignProviderSerial(int playerIndex)
    {
        if (isRefreshing) return;
        if (playerIndex < 0 || playerIndex >= playerDevice.Length) return;

        TMP_Dropdown dropdown = playerDevice[playerIndex];
        if (dropdown == null) return;

        int value = dropdown.value;
        if (value < 0 || value >= serialNumbers.Count)
        {
            Debug.LogWarning($"[DeviceSelector] 잘못된 드롭다운 인덱스({value}) 입니다.");
            return;
        }

        string serial = serialNumbers[value];

        if (DeviceSettingManager.instance == null)
        {
            Debug.LogError("[DeviceSelector] DeviceSettingManager 인스턴스를 찾을 수 없습니다.");
            return;
        }

        DeviceSettingManager.instance.SetSerial(playerIndex, serial);
        Debug.Log($"[DeviceSelector] Player{playerIndex + 1} 디바이스 선택: " +
                  (string.IsNullOrEmpty(serial) ? NoneLabel : serial) + " (저장하려면 세이브 버튼을 누르세요)");

        UpdateProviderStatusText();
    }

    /// <summary>
    /// 현재 인식중인 프로바이더/디바이스 ID를 화면에 표시한다.
    /// </summary>
    public void UpdateProviderStatusText()
    {
        if (providerStatusText == null) return;

        StringBuilder sb = new StringBuilder();
        sb.AppendLine($"인식된 디바이스: {Mathf.Max(0, serialNumbers.Count - 1)}개");
        sb.AppendLine(DescribeProvider(0));
        sb.Append(DescribeProvider(1));

        providerStatusText.text = sb.ToString();
    }

    private string DescribeProvider(int playerIndex)
    {
        string saved = GetSavedSerial(playerIndex);
        string current = GetCurrentDeviceSerial(playerIndex);
        string deviceId = GetCurrentDeviceId(playerIndex);

        string savedText = string.IsNullOrEmpty(saved) ? NoneLabel : saved;
        string currentText = string.IsNullOrEmpty(current) ? "인식 없음" : $"{current} (ID:{deviceId})";

        return $"P{playerIndex + 1} 설정: {savedText}\n     현재 인식: {currentText}";
    }

    private string GetCurrentDeviceId(int playerIndex)
    {
        if (playerIndex >= provider.Length || provider[playerIndex] == null) return "-";
        try
        {
            Device device = provider[playerIndex].CurrentDevice;
            return device != null ? device.DeviceID.ToString() : "-";
        }
        catch (Exception)
        {
            return "-";
        }
    }

    /// <summary>
    /// ScriptableObject(DeviceData)에 적힌 시리얼을 강제로 적용한다.
    /// 지금은 json 설정이 우선이라 쓰이지 않지만, 현장에서 임시로 고정할 때 쓸 수 있게 남겨둔다.
    /// </summary>
    public void SettingSerialNum()
    {
        if (deviceDatas == null || deviceDatas.Length < 2) return;
        if (provider[0] != null && deviceDatas[0] != null) provider[0].SpecificSerialNumber = deviceDatas[0].serialNumber;
        if (provider[1] != null && deviceDatas[1] != null) provider[1].SpecificSerialNumber = deviceDatas[1].serialNumber;
    }
}
