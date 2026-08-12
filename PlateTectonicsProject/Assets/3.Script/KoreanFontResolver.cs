using System.Collections.Generic;
using TMPro;
using UnityEngine;

/// <summary>
/// 코드로 만든 UI 텍스트나 드롭다운 항목에 한글이 깨지지 않는 TMP 폰트를 찾아준다.
///
/// 이 프로젝트는 설정창 라벨에 NotoSansKR-Medium SDF를 쓰지만,
/// 드롭다운(caption/item)은 TMP 기본값인 LiberationSans SDF로 남아 있어
/// "없음" 같은 한글을 넣으면 □로 깨진다. 그래서 표시 직전에 폰트를 보정한다.
/// </summary>
public static class KoreanFontResolver
{
    /// <summary>이 글자들이 모두 있어야 한글 폰트로 인정한다.</summary>
    private const string ProbeCharacters = "없음저장";

    private static TMP_FontAsset cached;

    /// <summary>
    /// 해당 폰트가 한글을 표시할 수 있는지 검사한다(폴백 폰트까지 포함).
    /// </summary>
    public static bool SupportsKorean(TMP_FontAsset font)
    {
        if (font == null) return false;

        for (int i = 0; i < ProbeCharacters.Length; i++)
        {
            if (!font.HasCharacter(ProbeCharacters[i], true, false)) return false;
        }
        return true;
    }

    /// <summary>
    /// 한글 표시가 가능한 폰트를 찾는다. 못 찾으면 null을 반환한다.
    /// </summary>
    /// <param name="preferred">인스펙터에서 직접 지정한 폰트(최우선).</param>
    /// <param name="searchRoot">먼저 뒤져볼 UI 루트(보통 설정창). 이미 한글이 나오는 라벨의 폰트를 빌려 쓴다.</param>
    public static TMP_FontAsset Resolve(TMP_FontAsset preferred, GameObject searchRoot)
    {
        if (SupportsKorean(preferred)) return preferred;
        if (SupportsKorean(cached)) return cached;

        // 1) 같은 UI 안에서 이미 한글을 잘 그리고 있는 라벨의 폰트를 그대로 쓴다.
        if (searchRoot != null)
        {
            TMP_Text[] texts = searchRoot.GetComponentsInChildren<TMP_Text>(true);
            for (int i = 0; i < texts.Length; i++)
            {
                if (texts[i] != null && SupportsKorean(texts[i].font))
                {
                    cached = texts[i].font;
                    return cached;
                }
            }
        }

        // 2) 프로젝트에 로드된 폰트 에셋 전체에서 찾는다(NotoSansKR 등).
        TMP_FontAsset[] loaded = Resources.FindObjectsOfTypeAll<TMP_FontAsset>();
        for (int i = 0; i < loaded.Length; i++)
        {
            if (SupportsKorean(loaded[i]))
            {
                cached = loaded[i];
                return cached;
            }
        }

        // 3) 마지막으로 TMP 기본 폰트를 확인한다.
        if (SupportsKorean(TMP_Settings.defaultFontAsset))
        {
            cached = TMP_Settings.defaultFontAsset;
            return cached;
        }

        Debug.LogWarning("[KoreanFontResolver] 한글을 표시할 수 있는 TMP 폰트를 찾지 못했습니다. " +
                         "인스펙터에서 한글 폰트를 직접 지정해 주세요.");
        return null;
    }

    /// <summary>
    /// 텍스트가 한글을 못 그리는 폰트를 쓰고 있으면 교체한다.
    /// 이미 한글이 되는 폰트면 디자인을 건드리지 않고 그대로 둔다.
    /// </summary>
    public static void ApplyIfNeeded(TMP_Text text, TMP_FontAsset koreanFont)
    {
        if (text == null || koreanFont == null) return;
        if (SupportsKorean(text.font)) return;

        text.font = koreanFont;
    }
}
