#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using UnityEditor;

// 随包导入的记录带有来源工程标记。只处理这两个路径，不改同名的第三方文档。
[InitializeOnLoad]
internal sealed class OBYFrameProjectRecords : AssetPostprocessor
{
    private const string OwnerPrefix = "OBYFrame.ProjectRecord.";
    private const string SnapshotPrefix = "OBYFrame.BeforeImport.";
    private const string NoSnapshot = "-"; // Base64 不含此字符，空字符串表示原文件为空。
    private static readonly string[] Paths =
    {
        "Assets/OBYFrameSkills/CHANGELOG.md",
        "Assets/OBYFrameSkills/PROJECT_STATUS.md"
    };

    static OBYFrameProjectRecords()
    {
        AssetDatabase.importPackageStarted += BeforeImport;
        AssetDatabase.importPackageCompleted += AfterImport;
        AssetDatabase.importPackageCancelled += ClearSnapshots;
        AssetDatabase.importPackageFailed += ImportFailed;
        AssemblyReloadEvents.beforeAssemblyReload += Unsubscribe;
    }

    private static void Unsubscribe()
    {
        AssetDatabase.importPackageStarted -= BeforeImport;
        AssetDatabase.importPackageCompleted -= AfterImport;
        AssetDatabase.importPackageCancelled -= ClearSnapshots;
        AssetDatabase.importPackageFailed -= ImportFailed;
        AssemblyReloadEvents.beforeAssemblyReload -= Unsubscribe;
    }

    // 更新框架时 Unity 可能先覆盖同路径文件。快照跨脚本重载保留，空文件也要保护。
    private static void BeforeImport(string packageName)
    {
        ClearSnapshots(packageName);
        foreach (string path in Paths)
        {
            if (File.Exists(path))
                SessionState.SetString(SnapshotPrefix + path, Convert.ToBase64String(File.ReadAllBytes(path)));
        }
    }

    private static void ClearSnapshots(string packageName)
    {
        foreach (string path in Paths) SessionState.EraseString(SnapshotPrefix + path);
    }

    private static void ImportFailed(string packageName, string error) => ClearSnapshots(packageName);

    private static void AfterImport(string packageName)
    {
        try
        {
            foreach (string path in Paths) InitializeRecord(path);
        }
        finally
        {
            ClearSnapshots(packageName);
        }
    }

    // 首次导入时脚本可能还未编译，收不到包事件。只检查本批实际导入的记录。
    private static void OnPostprocessAllAssets(string[] importedAssets, string[] deletedAssets,
        string[] movedAssets, string[] movedFromAssetPaths)
    {
        foreach (string path in Paths)
        {
            if (Array.IndexOf(importedAssets, path) >= 0) InitializeRecord(path);
        }
    }

    private static void InitializeRecord(string path)
    {
        if (!File.Exists(path)) return;
        AssetImporter importer = AssetImporter.GetAtPath(path);
        string marker = importer?.userData;
        if (string.IsNullOrEmpty(marker) || !marker.StartsWith(OwnerPrefix, StringComparison.Ordinal)
            || !Guid.TryParseExact(marker.Substring(OwnerPrefix.Length), "N", out Guid owner)) return;

        Guid project = PlayerSettings.productGUID;
        if (project == Guid.Empty) return;
        string snapshot = SessionState.GetString(SnapshotPrefix + path, NoSnapshot);
        if (owner == project && snapshot == NoSnapshot) return;

        byte[] content = snapshot == NoSnapshot ? Array.Empty<byte>() : Convert.FromBase64String(snapshot);
        bool changed = !File.ReadAllBytes(path).SequenceEqual(content);
        if (changed) File.WriteAllBytes(path, content);
        if (owner != project)
        {
            importer.userData = OwnerPrefix + project.ToString("N");
            importer.SaveAndReimport();
        }
        else if (changed)
        {
            AssetDatabase.ImportAsset(path);
        }
    }
}
#endif
