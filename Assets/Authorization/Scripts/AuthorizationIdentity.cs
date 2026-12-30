using System;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace Encryption
{
    /// <summary>本次启动的授权身份。授权、付款和 MQTT 共用已保存的服务端设备码。</summary>
    public sealed class AuthorizationIdentity
    {
        public string DeviceID { get; }
        public string ProductCode { get; }
        public LanguageType Language { get; }
        public string HardwareCode { get; }
        internal string MachineKey { get; }
        internal string DateKey { get; }
        internal string TimeKey { get; }
        internal string GrantSourceKey { get; }

        private AuthorizationIdentity(string deviceId, string productName, string product, LanguageType language)
        {
            DeviceID = deviceId;
            ProductCode = product;
            Language = language;
            string tag = language == LanguageType.英文 ? "EN" : "CN";
            string scope = tag + "|" + Digest(productName) + "|" + ProductCode;
            // 保持原有授权和付款接口的 32 位识别码格式，只改变 DeviceID 的来源。
            HardwareCode = Digest("OBY|AUTH|3|" + deviceId + "|" + scope).Substring(0, 32);
            // 重新取号后，旧设备的离线授权记录也必须隔离。
            string suffix = "_" + tag + "_V4_" + Digest(scope + "|" + deviceId).Substring(0, 32);
            MachineKey = "machineCode" + suffix;
            DateKey = "DateCode" + suffix;
            TimeKey = "TimeCode" + suffix;
            GrantSourceKey = "GrantSource" + suffix;
        }

        public static bool TryCreate(string deviceId, string product, LanguageType language, out AuthorizationIdentity identity)
        {
            identity = null;
            string name = Application.productName;
            if (!DeviceIdStore.IsValid(deviceId) || string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(product) ||
                (language != LanguageType.中文 && language != LanguageType.英文)) return false;
            identity = new AuthorizationIdentity(deviceId, name.Trim(), product.Trim(), language);
            return true;
        }

        internal static string Digest(string value)
        {
            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(value));
                return BitConverter.ToString(hash).Replace("-", string.Empty);
            }
        }
    }
}
