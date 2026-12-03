using System;
using System.Runtime.InteropServices;
using System.Security.Principal;
using OpenCMTools.Core.Analytics;

namespace OpenCMTools.Connectors.ActiveDirectory
{
    /// <summary>
    /// Native Windows CNG DPAPI-NG decryptor for Windows LAPS (msLAPS-EncryptedPassword).
    /// Uses built-in ncrypt.dll (NCryptUnprotectSecret) under the signed-in user's Kerberos/AD
    /// identity via KDS — zero PowerShell and zero external dependencies.
    /// </summary>
    internal static class WindowsLapsDecryptor
    {
        private const uint NcryptUnprotectNoDecrypt = 0x00000001;
        private const uint NcryptSilentFlag = 0x00000040;
        private const uint NcryptProtectionInfoTypeDescriptorString = 1;

        [DllImport("ncrypt.dll", SetLastError = false)]
        private static extern uint NCryptUnprotectSecret(
            out IntPtr phDescriptor,
            uint dwFlags,
            [In] byte[] pbProtectedBlob,
            uint cbProtectedBlob,
            IntPtr pMemPara,
            IntPtr hWnd,
            out IntPtr ppbData,
            out uint pcbData);

        [DllImport("ncrypt.dll", SetLastError = false)]
        private static extern uint NCryptGetProtectionDescriptorInfo(
            IntPtr hDescriptor,
            IntPtr pMemPara,
            uint dwInfoType,
            out IntPtr ppvInfo);

        [DllImport("ncrypt.dll", SetLastError = false)]
        private static extern uint NCryptCloseProtectionDescriptor(IntPtr hDescriptor);

        [DllImport("kernel32.dll", SetLastError = false)]
        private static extern IntPtr LocalFree(IntPtr hMem);

        public static bool TryDecrypt(
            byte[] encryptedAttributeValue,
            out string decryptedJson,
            out string authorizedDecryptor,
            out string errorMessage)
        {
            decryptedJson = string.Empty;
            authorizedDecryptor = string.Empty;
            errorMessage = string.Empty;

            var payload = WindowsLapsBlobParser.ExtractDpapiNgPayload(encryptedAttributeValue);
            if (payload.Length == 0)
            {
                errorMessage = "msLAPS-EncryptedPassword attribute did not contain a valid Windows LAPS encrypted payload.";
                return false;
            }

            IntPtr hDescriptor = IntPtr.Zero;
            IntPtr pData = IntPtr.Zero;
            uint cbData = 0;

            try
            {
                uint status = NCryptUnprotectSecret(
                    out hDescriptor,
                    NcryptSilentFlag,
                    payload,
                    (uint)payload.Length,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    out pData,
                    out cbData);

                if (status == 0 && pData != IntPtr.Zero && cbData > 0)
                {
                    var plainBytes = new byte[cbData];
                    try
                    {
                        Marshal.Copy(pData, plainBytes, 0, (int)cbData);
                        decryptedJson = WindowsLapsBlobParser.DecodePlaintextBytes(plainBytes);
                        if (hDescriptor != IntPtr.Zero)
                        {
                            authorizedDecryptor = ReadDescriptorPrincipal(hDescriptor);
                        }
                        return !string.IsNullOrWhiteSpace(decryptedJson);
                    }
                    finally
                    {
                        Array.Clear(plainBytes, 0, plainBytes.Length);
                    }
                }

                // Decryption failed — inspect descriptor header without decrypting so we can tell the admin who is authorized
                authorizedDecryptor = TryInspectAuthorizedDecryptor(payload);
                string hex = $"0x{status:X8}";
                string principalNote = string.IsNullOrWhiteSpace(authorizedDecryptor)
                    ? string.Empty
                    : $" Authorized decryptor: {authorizedDecryptor}.";

                errorMessage = status == 0x80090020 || status == 0x80090029 || status == 0x80090016 || status == 0x80070005
                    ? $"Current account is not authorized to decrypt msLAPS-EncryptedPassword ({hex}).{principalNote}"
                    : $"Unable to decrypt msLAPS-EncryptedPassword via Windows DPAPI-NG ({hex}).{principalNote}";
                return false;
            }
            catch (Exception ex)
            {
                errorMessage = $"Windows DPAPI-NG decryption failed: {ex.Message}";
                return false;
            }
            finally
            {
                if (pData != IntPtr.Zero)
                {
                    if (cbData > 0 && cbData <= 1024 * 1024)
                    {
                        // Wipe unmanaged plaintext buffer before releasing it
                        var zero = new byte[cbData];
                        Marshal.Copy(zero, 0, pData, (int)cbData);
                    }
                    LocalFree(pData);
                }

                if (hDescriptor != IntPtr.Zero)
                {
                    NCryptCloseProtectionDescriptor(hDescriptor);
                }
            }
        }

        private static string TryInspectAuthorizedDecryptor(byte[] payload)
        {
            IntPtr hDesc = IntPtr.Zero;
            IntPtr pDummy = IntPtr.Zero;
            try
            {
                uint status = NCryptUnprotectSecret(
                    out hDesc,
                    NcryptUnprotectNoDecrypt | NcryptSilentFlag,
                    payload,
                    (uint)payload.Length,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    out pDummy,
                    out _);

                if (status == 0 && hDesc != IntPtr.Zero)
                {
                    return ReadDescriptorPrincipal(hDesc);
                }
            }
            catch { }
            finally
            {
                if (pDummy != IntPtr.Zero) LocalFree(pDummy);
                if (hDesc != IntPtr.Zero) NCryptCloseProtectionDescriptor(hDesc);
            }
            return string.Empty;
        }

        private static string ReadDescriptorPrincipal(IntPtr hDescriptor)
        {
            IntPtr pInfo = IntPtr.Zero;
            try
            {
                uint status = NCryptGetProtectionDescriptorInfo(
                    hDescriptor,
                    IntPtr.Zero,
                    NcryptProtectionInfoTypeDescriptorString,
                    out pInfo);

                if (status != 0 || pInfo == IntPtr.Zero) return string.Empty;

                var raw = Marshal.PtrToStringUni(pInfo)?.Trim() ?? string.Empty;
                if (raw.StartsWith("SID=", StringComparison.OrdinalIgnoreCase))
                {
                    var sidText = raw.Substring(4).Trim();
                    try
                    {
                        var sid = new SecurityIdentifier(sidText);
                        var account = sid.Translate(typeof(NTAccount)) as NTAccount;
                        if (account != null && !string.IsNullOrWhiteSpace(account.Value))
                        {
                            return account.Value;
                        }
                    }
                    catch
                    {
                        return sidText;
                    }
                }
                return raw;
            }
            catch
            {
                return string.Empty;
            }
            finally
            {
                if (pInfo != IntPtr.Zero) LocalFree(pInfo);
            }
        }
    }
}
