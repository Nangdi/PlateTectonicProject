using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Playables;
using System.IO;
using System.Text;
using Leap;

[System.Serializable]
public class JsonData
{
    public string P1SerialNum;
    public string P2SerialNum;
    public float handHeight;
    public float handStability;
    public float motionSensitivity;
    public float mouseSpeed;

    /// <summary>
    /// 저장된 값이 비어있거나 깨졌을 때 사용하는 기본값.
    /// </summary>
    public static JsonData CreateDefault()
    {
        return new JsonData
        {
            P1SerialNum = "",
            P2SerialNum = "",
            handHeight = 0.3f,
            handStability = 0.5f,
            motionSensitivity = 0.5f,
            mouseSpeed = 0.5f,
        };
    }

    /// <summary>
    /// 값 범위를 보정한다. json이 손상됐거나 예전 포맷이어도 게임이 깨지지 않게 한다.
    /// </summary>
    public void Sanitize()
    {
        P1SerialNum = SanitizeSerial(P1SerialNum);
        P2SerialNum = SanitizeSerial(P2SerialNum);

        handHeight = SanitizeFloat(handHeight, 0.3f);
        handStability = SanitizeFloat(handStability, 0.5f);
        motionSensitivity = SanitizeFloat(motionSensitivity, 0.5f);
        mouseSpeed = SanitizeFloat(mouseSpeed, 0.5f);
    }

    private static string SanitizeSerial(string value)
    {
        // 시리얼 넘버 앞뒤 공백은 Leap의 SerialNumber 비교(==)를 실패시키므로 반드시 제거한다.
        return string.IsNullOrEmpty(value) ? "" : value.Trim();
    }

    private static float SanitizeFloat(float value, float fallback)
    {
        if (float.IsNaN(value) || float.IsInfinity(value)) return fallback;
        return Mathf.Clamp01(value);
    }

    public JsonData Clone()
    {
        return (JsonData)MemberwiseClone();
    }
}

public class DeviceSettingManager : MonoBehaviour
{
    public static DeviceSettingManager instance;

    /// <summary>디바이스 미지정("없음")을 뜻하는 값.</summary>
    public const string NoDevice = "";

    public JsonData jsondata;

    [SerializeField]
    LeapServiceProvider provider1;
    [SerializeField]
    LeapServiceProvider provider2;

    private string filePath;
    private string backupPath;
    private string tempPath;

    /// <summary>애플리케이션 종료 중에는 파일을 건드리지 않는다.</summary>
    private static bool isQuitting;

    /// <summary>마지막 저장 성공 여부 / 시각 (UI 표시용).</summary>
    public bool LastSaveSucceeded { get; private set; }
    public string LastSaveMessage { get; private set; } = "";
    public string FilePath { get { return filePath; } }

    private void Awake()
    {
        // 싱글턴 중복 방지: 씬을 재로드해도 instance가 파괴된 오브젝트를 가리키지 않게 한다.
        if (instance != null && instance != this)
        {
            Debug.LogWarning("[DeviceSettingManager] 인스턴스가 이미 존재해 중복 컴포넌트를 제거합니다.");
            Destroy(this);
            return;
        }
        instance = this;
        isQuitting = false;

        filePath = Path.Combine(Application.persistentDataPath, "gameData.json");
        backupPath = filePath + ".bak";
        tempPath = filePath + ".tmp";

        LoadData();
        ApplyToProviders();
    }

    private void OnApplicationQuit()
    {
        isQuitting = true;
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    public LeapServiceProvider GetProvider(int playerIndex)
    {
        return playerIndex == 0 ? provider1 : provider2;
    }

    public string GetSerial(int playerIndex)
    {
        if (jsondata == null) return NoDevice;
        return playerIndex == 0 ? jsondata.P1SerialNum : jsondata.P2SerialNum;
    }

    /// <summary>
    /// 메모리상의 설정만 바꾼다. 실제 파일 저장은 SaveData()를 호출해야 한다.
    /// </summary>
    public void SetSerial(int playerIndex, string serial)
    {
        if (jsondata == null) jsondata = JsonData.CreateDefault();
        serial = string.IsNullOrEmpty(serial) ? NoDevice : serial.Trim();

        if (playerIndex == 0) jsondata.P1SerialNum = serial;
        else jsondata.P2SerialNum = serial;

        ApplyToProvider(playerIndex, serial);
    }

    /// <summary>
    /// 저장된 시리얼을 두 프로바이더에 반영한다.
    /// </summary>
    public void ApplyToProviders()
    {
        ApplyToProvider(0, GetSerial(0));
        ApplyToProvider(1, GetSerial(1));
    }

    private void ApplyToProvider(int playerIndex, string serial)
    {
        LeapServiceProvider provider = GetProvider(playerIndex);
        if (provider == null)
        {
            Debug.LogWarning($"[DeviceSettingManager] Player{playerIndex + 1}의 LeapServiceProvider가 연결되어 있지 않습니다.");
            return;
        }

        if (provider.CurrentMultipleDeviceMode != LeapServiceProvider.MultipleDeviceMode.Specific)
        {
            // Specific 모드가 아니면 SpecificSerialNumber 세터가 경고만 내고 아무것도 하지 않는다.
            Debug.LogWarning($"[DeviceSettingManager] Player{playerIndex + 1} 프로바이더의 Multiple Device Mode가 'Specific'이 아니라 시리얼 지정을 건너뜁니다.");
            return;
        }

        provider.SpecificSerialNumber = serial ?? NoDevice;
    }

    /// <summary>
    /// 현재 프로바이더가 실제로 물고 있는 디바이스 시리얼(없으면 빈 문자열).
    /// </summary>
    public string GetCurrentDeviceSerial(int playerIndex)
    {
        LeapServiceProvider provider = GetProvider(playerIndex);
        if (provider == null) return "";

        try
        {
            Device device = provider.CurrentDevice;
            return device != null ? device.SerialNumber : "";
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[DeviceSettingManager] CurrentDevice 조회 실패: {e.Message}");
            return "";
        }
    }

    /// <summary>
    /// 임시파일 → 교체 방식으로 저장한다. 저장 중 크래시가 나도 기존 파일이나 백업본이 남는다.
    /// </summary>
    public bool SaveData()
    {
        if (isQuitting)
        {
            // 종료 중 OnDisable 체인에서 불려도 파일을 건드리지 않는다.
            return false;
        }

        if (jsondata == null) jsondata = JsonData.CreateDefault();
        jsondata.Sanitize();

        try
        {
            string json = JsonUtility.ToJson(jsondata, true);

            if (string.IsNullOrEmpty(json) || json == "{}")
            {
                throw new InvalidOperationException("직렬화 결과가 비어 있습니다.");
            }

            string directory = Path.GetDirectoryName(filePath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            // 1) 임시 파일에 먼저 완전히 쓴다.
            File.WriteAllText(tempPath, json, new UTF8Encoding(false));

            // 2) 쓴 내용을 즉시 되읽어 검증한다.
            string verify = File.ReadAllText(tempPath, Encoding.UTF8);
            JsonUtility.FromJson<JsonData>(verify);

            // 3) 원자적으로 교체한다(기존 파일은 .bak으로 보존).
            if (File.Exists(filePath))
            {
                File.Replace(tempPath, filePath, backupPath, true);
            }
            else
            {
                File.Move(tempPath, filePath);
            }

            LastSaveSucceeded = true;
            LastSaveMessage = "저장 완료";
            Debug.Log($"[DeviceSettingManager] 설정 저장 완료: {filePath}\n{json}");
            return true;
        }
        catch (Exception e)
        {
            LastSaveSucceeded = false;
            LastSaveMessage = "저장 실패: " + e.Message;
            Debug.LogError($"[DeviceSettingManager] 설정 저장 실패({filePath}): {e}");

            TryDeleteTemp();
            return false;
        }
    }

    private void TryDeleteTemp()
    {
        try
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[DeviceSettingManager] 임시 파일 삭제 실패: " + e.Message);
        }
    }

    /// <summary>
    /// 본 파일 → 백업 파일 → 기본값 순서로 시도한다. 어떤 경우에도 jsondata는 null이 되지 않는다.
    /// </summary>
    public void LoadData()
    {
        // 인스펙터에 값이 채워져 있으면 그것을 기본값으로 쓰고, 비어 있으면 코드 기본값을 쓴다.
        JsonData fallback = jsondata != null ? jsondata.Clone() : JsonData.CreateDefault();
        fallback.Sanitize();

        if (TryLoadFrom(filePath, out JsonData loaded))
        {
            jsondata = loaded;
            Debug.Log($"[DeviceSettingManager] 설정 불러오기 성공: {filePath}");
            return;
        }

        if (TryLoadFrom(backupPath, out loaded))
        {
            jsondata = loaded;
            Debug.LogWarning($"[DeviceSettingManager] 본 파일이 손상되어 백업본에서 복구했습니다: {backupPath}");
            // 복구한 내용을 본 파일로 되돌려 놓는다.
            SaveData();
            return;
        }

        jsondata = fallback;
        if (File.Exists(filePath))
        {
            Debug.LogError("[DeviceSettingManager] 설정 파일을 읽지 못해 기본값으로 시작합니다.");
        }
        else
        {
            Debug.Log("[DeviceSettingManager] 저장된 설정이 없어 기본값으로 시작합니다.");
        }
    }

    private bool TryLoadFrom(string path, out JsonData result)
    {
        result = null;

        try
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;

            string json = File.ReadAllText(path, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(json)) return false;

            JsonData parsed = JsonUtility.FromJson<JsonData>(json);
            if (parsed == null) return false;

            parsed.Sanitize();
            result = parsed;
            return true;
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[DeviceSettingManager] 설정 읽기 실패({path}): {e.Message}");
            return false;
        }
    }
}
