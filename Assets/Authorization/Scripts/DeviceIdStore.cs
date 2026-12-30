using System;
using System.Collections.Generic;
using System.IO;
using System.Security;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Encryption
{
    // 索引只记录本产品成功落盘的副本。读取时按本机目录白名单匹配，绝不直接打开索引提供的路径。
    internal sealed class DeviceIdStore
    {
        private const string IdFile = "DeviceId.txt";
        private const string IndexKey = "OBYFrame.DeviceId.Paths.v1";
        private readonly Func<string> readSettings;
        private readonly Action<string> writeSettings;
        private const string IndexFile = "DeviceId.paths.json";
        private readonly string indexPath;
        private readonly string userFile;
        private readonly string userIndexPath;
        private readonly List<string> files = new List<string>();
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        internal bool IsMultiDrive => indexPath != null;

#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
        // Unity 6 Windows IL2CPP 不支持 DriveInfo 的卷格式和类型查询。
        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, ExactSpelling = true)]
        private static extern DriveType GetDriveTypeW(string rootPath);
#endif

        internal static DeviceIdStore ForCurrentPlatform()
        {
#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
            string root = Path.GetPathRoot(Path.GetFullPath(Application.dataPath));
            string product = Directory.GetParent(AESEncryption.GetFilePath(IdFile)).Name;
            var roots = new List<string>();
            foreach (string driveRoot in Environment.GetLogicalDrives())
            {
                if (GetDriveTypeW(driveRoot) == DriveType.Fixed && Directory.Exists(driveRoot))
                    roots.Add(driveRoot);
            }
            // Windows 的 PlayerPrefs 使用当前用户、公司名和产品名对应的注册表项。
            return new DeviceIdStore(root, product, roots,
                () => PlayerPrefs.GetString(IndexKey, string.Empty),
                json =>
                {
                    PlayerPrefs.SetString(IndexKey, json);
                    PlayerPrefs.Save();
                }, Application.persistentDataPath);
#elif UNITY_ANDROID && !UNITY_EDITOR
            return new DeviceIdStore(AESEncryption.GetAuthorizationPath(IdFile), AESEncryption.GetFilePath(IdFile));
#else
            return new DeviceIdStore(AESEncryption.GetAuthorizationPath(IdFile));
#endif
        }

        internal DeviceIdStore(string file, string publicCopy = null)
        {
            files.Add(file);
            if (!string.IsNullOrWhiteSpace(publicCopy) && publicCopy != file) files.Add(publicCopy);
        }

        internal DeviceIdStore(string appRoot, string product, IEnumerable<string> roots,
            Func<string> readSettings, Action<string> writeSettings, string userDirectory = null)
        {
            this.readSettings = readSettings;
            this.writeSettings = writeSettings;
            foreach (string root in roots)
            {
                string directory = Path.Combine(root, "OBYFrame", product);
                string file = Path.Combine(directory, IdFile);
                if (string.Equals(root, appRoot, StringComparison.OrdinalIgnoreCase))
                {
                    indexPath = Path.Combine(directory, IndexFile);
                    files.Insert(0, file);
                }
                else files.Add(file);
            }
            if (indexPath == null) throw new IOException("软件所在盘必须是就绪的本机固定盘。");
            // 受限账户可能无权在任何盘的根目录建文件夹。只允许本应用自己的用户目录兜底。
            if (!string.IsNullOrWhiteSpace(userDirectory) && Path.IsPathRooted(userDirectory))
            {
                userFile = Path.Combine(userDirectory, IdFile);
                userIndexPath = Path.Combine(userDirectory, IndexFile);
                files.Add(userFile);
            }
        }

        // 雪花 ID 按原始字符串处理，禁止把 JSON 数值或错误响应当成设备号。
        internal static bool IsValid(string value)
        {
            if (string.IsNullOrEmpty(value) || value.Length > 20) return false;
            bool nonzero = false;
            foreach (char c in value)
            {
                if (c < '0' || c > '9') return false;
                if (c != '0') nonzero = true;
            }
            return nonzero;
        }

        internal static string ParseResponse(string json)
        {
            if (string.IsNullOrWhiteSpace(json) || json.Length > 16384) return null;
            try
            {
                JObject result = JObject.Parse(json);
                if (result["Tag"]?.Type != JTokenType.Integer || result["Tag"].ToString() != "1" ||
                    result["Data"]?.Type != JTokenType.String) return null;
                string value = (string)result["Data"];
                return IsValid(value) ? value : null;
            }
            catch (JsonException) { return null; }
        }

        internal string Read()
        {
            if (!IsMultiDrive)
            {
                string primary = ReadId(files[0]);
                if (files.Count == 1) return primary;

                // Android 两个位置固定。冲突时保留应用专属目录的有效号码，避免公共文件替换现有身份。
                string shared = ReadId(files[1]);
                string chosen = primary ?? shared;
                if (chosen != null && primary != shared)
                {
                    string target = primary == null ? files[0] : files[1];
                    if (!WriteText(target, chosen))
                        Debug.LogWarning("[OBYFrame] 设备码有一份未能恢复，保留有效记录，下次启动重试。");
                }
                return chosen;
            }
            string disk = ReadText(indexPath, 32768);
            string settings = ReadSettings();
            var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string checksum = AddPaths(disk, listed);
            if (checksum == null && userIndexPath != null)
            {
                disk = ReadText(userIndexPath, 32768);
                checksum = AddPaths(disk, listed);
            }
            var backup = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string otherChecksum = AddPaths(settings, backup);
            if (checksum == null && otherChecksum == null) return null;

            // 两份索引属于同一设备时合并路径。有冲突时优先使用软件所在盘能验证的设备码。
            if (checksum == otherChecksum) listed.UnionWith(backup);
            var valid = new List<string>();
            string id = FindId(listed, checksum, valid);
            if (id == null && otherChecksum != null && checksum != otherChecksum)
            {
                checksum = otherChecksum;
                id = FindId(backup, checksum, valid);
            }

            // 即使某份索引暂时不可写，也允许使用已验证的副本。只删索引项，不删除文件。
            WriteIndexes(checksum, valid, disk, settings);
            return id;
        }

        private static string AddPaths(string json, HashSet<string> paths)
        {
            if (string.IsNullOrWhiteSpace(json) || json.Length > 32768) return null;
            try
            {
                var index = JObject.Parse(json);
                if (!(index["paths"] is JArray entries) || index["checksum"]?.Type != JTokenType.String) return null;
                string checksum = (string)index["checksum"];
                if (checksum.Length != 64) return null;
                foreach (JToken p in entries)
                    if (p.Type == JTokenType.String) paths.Add((string)p);
                return checksum;
            }
            catch (JsonException) { return null; }
        }

        private string FindId(HashSet<string> listed, string checksum, List<string> valid)
        {
            string id = null;
            foreach (string file in files)
            {
                if (!listed.Contains(file)) continue;
                string candidate = ReadId(file);
                if (candidate == null || AuthorizationIdentity.Digest(candidate) != checksum) continue;
                id = candidate;
                valid.Add(file);
            }
            return id;
        }

        internal bool Save(string id)
        {
            if (!IsValid(id)) return false;
            if (!IsMultiDrive)
            {
                bool primary = WriteText(files[0], id);
                if (files.Count == 1) return primary;
                bool shared = WriteText(files[1], id);
                if (primary != shared)
                    Debug.LogWarning("[OBYFrame] 设备码只保存到一个目录，请检查存储权限和剩余空间。");
                return primary || shared;
            }
            var saved = new List<string>();
            foreach (string file in files)
            {
                if (file == userFile && saved.Count > 0) continue;
                if (WriteText(file, id)) saved.Add(file);
            }
            return saved.Count > 0 && WriteIndexes(AuthorizationIdentity.Digest(id), saved, null, null);
        }

        private string ReadSettings()
        {
            try { return readSettings(); }
            catch (Exception e) when (e is PlayerPrefsException || IsFileError(e)) { return null; }
        }

        private bool WriteIndexes(string checksum, List<string> paths, string disk, string settings)
        {
            var index = new JObject { ["checksum"] = checksum, ["paths"] = new JArray(paths) };
            string json = index.ToString(Formatting.None);
            bool diskOk = disk == json || WriteText(indexPath, json);
            if (!diskOk && userIndexPath != null) diskOk = WriteText(userIndexPath, json);
            bool settingsOk = settings == json;
            if (!settingsOk)
            {
                try
                {
                    writeSettings(json);
                    settingsOk = ReadSettings() == json;
                }
                catch (Exception e) when (e is PlayerPrefsException || IsFileError(e)) { }
            }
            if (!diskOk || !settingsOk)
                Debug.LogWarning("[OBYFrame] 设备码路径索引保存不完整，请检查软件所在盘和用户设置的写入权限。");
            return diskOk || settingsOk;
        }

        private string ReadId(string path)
        {
            string id = ReadText(path, 64)?.Trim();
            return IsValid(id) ? id : null;
        }

        private string ReadText(string path, int limit)
        {
            try
            {
                if (!File.Exists(path) || !IsSafePath(path)) return null;
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (stream.Length == 0 || stream.Length > limit) return null;
                    using (var reader = new StreamReader(stream, Utf8)) return reader.ReadToEnd();
                }
            }
            catch (Exception e) when (IsFileError(e)) { return null; }
        }

        private bool IsSafePath(string path)
        {
            if (!IsMultiDrive) return true;
            // Windows 跳过目录联接和文件符号链接，防止把副本写到其他位置。
            if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return false;
            for (var dir = Directory.GetParent(path); dir != null; dir = dir.Parent)
                if (dir.Exists && (dir.Attributes & FileAttributes.ReparsePoint) != 0) return false;
            return true;
        }

        private bool WriteText(string path, string value)
        {
            string pending = null;
            try
            {
                if (!IsSafePath(path)) return false;
                string directory = Path.GetDirectoryName(path);
                Directory.CreateDirectory(directory);
                string temp = Path.Combine(directory, Path.GetRandomFileName());
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    pending = temp;
                    byte[] bytes = Utf8.GetBytes(value);
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                if (File.Exists(path)) File.Replace(pending, path, null);
                else File.Move(pending, path);
                pending = null;
                return ReadText(path, 32768) == value;
            }
            catch (Exception e) when (IsFileError(e)) { return false; }
            finally
            {
                if (pending != null)
                {
                    try { File.Delete(pending); }
                    catch (Exception e) when (IsFileError(e)) { }
                }
            }
        }

        internal static bool IsFileError(Exception e) => e is IOException || e is UnauthorizedAccessException ||
            e is SecurityException || e is NotSupportedException || e is ArgumentException;
    }
}
