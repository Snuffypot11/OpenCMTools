using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace OpenCMTools.Core.Analytics
{
    /// <summary>
    /// Pure managed parser for Windows LAPS binary headers (msLAPS-EncryptedPassword)
    /// and JSON payloads (msLAPS-Password / decrypted msLAPS-EncryptedPassword).
    /// </summary>
    public static class WindowsLapsBlobParser
    {
        public const int EncryptedHeaderLength = 16;

        [DataContract]
        private sealed class WindowsLapsPayloadDto
        {
            [DataMember(Name = "n")]
            public string? AccountName { get; set; }

            [DataMember(Name = "p")]
            public string? Password { get; set; }

            [DataMember(Name = "t")]
            public string? UpdateTimestampHex { get; set; }
        }

        /// <summary>
        /// Strips the 16-byte Windows LAPS header from msLAPS-EncryptedPassword:
        /// bytes 0..3 UpperDateTimeStamp, 4..7 LowerDateTimeStamp,
        /// 8..11 EncryptedBufferSize, 12..15 FlagsReserved, 16..end DPAPI-NG blob.
        /// </summary>
        public static byte[] ExtractDpapiNgPayload(byte[] encryptedAttributeValue)
        {
            if (encryptedAttributeValue == null || encryptedAttributeValue.Length <= EncryptedHeaderLength)
            {
                return Array.Empty<byte>();
            }

            uint declaredLength = BitConverter.ToUInt32(encryptedAttributeValue, 8);
            int remaining = encryptedAttributeValue.Length - EncryptedHeaderLength;
            int payloadLength = (declaredLength > 0 && declaredLength <= (uint)remaining)
                ? (int)declaredLength
                : remaining;

            var payload = new byte[payloadLength];
            Buffer.BlockCopy(encryptedAttributeValue, EncryptedHeaderLength, payload, 0, payloadLength);
            return payload;
        }

        /// <summary>
        /// Decodes the decrypted DPAPI-NG plaintext bytes from Windows LAPS.
        /// Windows LAPS stores UTF-16LE JSON (often null-terminated); falls back to UTF-8 if needed.
        /// </summary>
        public static string DecodePlaintextBytes(byte[] plainBytes)
        {
            if (plainBytes == null || plainBytes.Length == 0)
            {
                return string.Empty;
            }

            // Standard Windows LAPS uses UTF-16LE (e.g. '{' = 0x7B 0x00)
            bool looksUtf16Le = plainBytes.Length >= 2 && plainBytes[1] == 0x00;
            string decoded = looksUtf16Le
                ? Encoding.Unicode.GetString(plainBytes)
                : Encoding.UTF8.GetString(plainBytes);

            return decoded.TrimEnd('\0').Trim();
        }

        /// <summary>
        /// Parses Windows LAPS JSON payload: {"n":"Administrator","t":"1d8161b41c41cde","p":"secret"}
        /// Safely handles JSON-escaped quotes, backslashes, and Unicode sequences inside passwords.
        /// </summary>
        public static (string Account, string Password) ParseWindowsLapsJson(string rawJson)
        {
            if (string.IsNullOrWhiteSpace(rawJson))
            {
                return ("Administrator", string.Empty);
            }

            var trimmed = rawJson.Trim().TrimEnd('\0');
            try
            {
                var serializer = new DataContractJsonSerializer(typeof(WindowsLapsPayloadDto));
                using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(trimmed)))
                {
                    if (serializer.ReadObject(ms) is WindowsLapsPayloadDto dto && dto.Password != null)
                    {
                        var account = string.IsNullOrWhiteSpace(dto.AccountName) ? "Administrator" : dto.AccountName!;
                        return (account, dto.Password);
                    }
                }
            }
            catch
            {
                // Fall back to raw text if payload is not valid JSON
            }

            return ("Administrator", trimmed);
        }
    }
}
