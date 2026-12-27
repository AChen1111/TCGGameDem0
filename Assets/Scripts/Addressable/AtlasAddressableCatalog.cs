using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.U2D;

[CreateAssetMenu(fileName = "AtlasCatalog", menuName = "TCG/Addressable/Atlas Catalog")]
public sealed class AtlasAddressableCatalog : AddressableCatalog<AssetReferenceT<SpriteAtlas>>
{
    // 只保存原图的软引用，图集目录常驻时不会加载整套高清资源。
    [SerializeField] List<AddressableEntry<AssetReferenceT<Texture2D>>> m_originals = new();
    readonly Dictionary<string, AssetReferenceT<Texture2D>> m_originalMap = new();

    internal void BuildOriginalMap()
    {
        m_originalMap.Clear();
        foreach (var entry in m_originals) m_originalMap.Add(entry.assetName, entry.reference);
    }

    internal AssetReferenceT<Texture2D> Original(string address) => m_originalMap[address];

#if UNITY_EDITOR
    public void EditorSetOriginals(List<AddressableEntry<AssetReferenceT<Texture2D>>> entries) => m_originals = entries;
#endif
}
