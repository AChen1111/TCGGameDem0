using Cysharp.Threading.Tasks;

/// <summary>列表使用四分之一尺寸图集，桌面使用半尺寸图集，放大时单独申请原图。</summary>
public enum CardArtQuality { Thumbnail, Standard, High }

/// <summary>分池 poolKey 到 Addressable 卡包目录. CardAll 用抽卡结果的 sourcePool, 不在此映射.</summary>
public static class CardPoolAddress
{
    public const string Card01 = "CardBag01_BlueEyes";
    public const string Card02 = "CardBag02_Hero";
    public const string Card03 = "CardBag03_SkyStriker";
    public const string Card04 = "CardBag04_Dragonmaid";

    public static bool IsKnownDrawPool(string poolKey)
    {
        return poolKey is "Card01" or "Card02" or "Card03" or "Card04" or "CardGeneric" or "CardAll";
    }

    public static bool TryGetBagFolder(string poolKey, out string folder)
    {
        switch (poolKey)
        {
            case "Card01":
                folder = Card01;
                return true;
            case "Card02":
                folder = Card02;
                return true;
            case "Card03":
                folder = Card03;
                return true;
            case "Card04":
                folder = Card04;
                return true;
            default:
                folder = null;
                return false;
        }
    }

    public const string OriginalPrefix = "CardArt/High/";

    public static string AtlasTag(GameLanguage language, string sourcePool, CardArtQuality quality) =>
        "Cards_" + Locale(language) + "_" + sourcePool + "_" + quality;

    public static string OriginalAddress(GameLanguage language, string sourcePool, string artId) =>
        OriginalPrefix + Locale(language) + "/" + sourcePool + "_" + artId;

    internal static string Locale(GameLanguage language) => language == GameLanguage.English ? "EN" : "CN";

    public static UniTask<CardArtwork> LoadCardArtworkAsync(string poolKey, string cardId, ResourceLease lease) =>
        LoadCardArtworkAsync(poolKey, cardId, lease, CardArtQuality.Standard);

    public static UniTask<CardArtwork> LoadCardArtworkAsync(string poolKey, string artId, ResourceLease lease, CardArtQuality quality)
    {
        var language = LocalizationService.CurrentLanguage;
        return quality == CardArtQuality.High
            ? AddressableLoader.Instance.LoadCardOriginal(OriginalAddress(language, poolKey, artId), lease)
            : AddressableLoader.Instance.LoadCardArtwork(AtlasTag(language, poolKey, quality), poolKey, artId, lease);
    }
}
