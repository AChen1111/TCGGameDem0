using System.IO;
using System.Linq;
using UnityEditor;

/// <summary>按美术目录中需要恢复的条目导入，已配置的本地骨骼不重复导入。</summary>
public static class BattleCutinImporter
{
    public static string Import()
    {
        string root = EditorPrefs.GetString("AChen.SpineRecovery.SourceFolder");
        int imported = 0;
        foreach (var spec in CardCutinCatalog.Read().Where(s => s.sourceFolder.Length > 0))
        {
            if (File.Exists(spec.skeleton)) continue;
            if (!Directory.Exists(root)) throw new DirectoryNotFoundException("请先在 Spine 恢复资源窗口选择资源根目录");
            string destination = Path.GetDirectoryName(spec.skeleton).Replace('\\', '/');
            SpineRecoveryImporter.ImportOne(Path.Combine(root, spec.sourceFolder), destination);
            imported++;
        }
        AssetDatabase.SaveAssets();
        return "已导入 " + imported + " 张召唤演出资源";
    }
}
