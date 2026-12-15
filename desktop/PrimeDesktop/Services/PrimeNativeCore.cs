using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace PrimeDesktop.Services;

/// <summary>
/// Bridge to high-performance Rust Native Core (prime_native.dll).
/// Provides hardware acceleration, Blake3/SHA-256 hashing, AES-256-GCM encryption,
/// 5-byte protocol framing, and device anonymization with seamless managed fallback.
/// </summary>
public static class PrimeNativeCore
{
    private const string DllName = "prime_native.dll";

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, EntryPoint = "prime_native_version")]
    private static extern IntPtr NativeVersion();

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, EntryPoint = "prime_native_is_healthy")]
    private static extern int NativeIsHealthy();

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, EntryPoint = "prime_crypto_derive_key")]
    private static extern int NativeDeriveKey(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string passphrase,
        byte[] outKey);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, EntryPoint = "prime_crypto_encrypt_aes256_gcm")]
    private static extern int NativeEncrypt(
        byte[] plaintext,
        UIntPtr plainLen,
        byte[] key32,
        byte[] outBuf,
        UIntPtr outBufMax,
        out UIntPtr outLen);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, EntryPoint = "prime_crypto_decrypt_aes256_gcm")]
    private static extern int NativeDecrypt(
        byte[] ciphertext,
        UIntPtr cipherLen,
        byte[] key32,
        byte[] outBuf,
        UIntPtr outBufMax,
        out UIntPtr outLen);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, EntryPoint = "prime_hash_sha256")]
    private static extern int NativeHashSha256(byte[] data, UIntPtr len, byte[] outHex, UIntPtr max);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, EntryPoint = "prime_hash_blake3")]
    private static extern int NativeHashBlake3(byte[] data, UIntPtr len, byte[] outHex, UIntPtr max);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, EntryPoint = "prime_packet_build_frame")]
    private static extern int NativeBuildFrame(
        byte packetType,
        byte[]? payload,
        UIntPtr payloadLen,
        byte[] outFrame,
        UIntPtr outFrameMax,
        out UIntPtr outFrameLen);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, EntryPoint = "prime_packet_parse_header")]
    private static extern int NativeParseHeader(byte[] header5, out byte outType, out uint outLen);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, EntryPoint = "prime_anonymize_peer_id")]
    private static extern int NativeAnonymizePeerId(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string hardwareId,
        byte[] outBuf,
        UIntPtr max);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, EntryPoint = "prime_is_hardware_identifier")]
    private static extern int NativeIsHardwareIdentifier([MarshalAs(UnmanagedType.LPUTF8Str)] string id);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, EntryPoint = "prime_protocol_is_client_initiator")]
    private static extern int NativeIsClientInitiator(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string localName,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string remoteName);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, EntryPoint = "prime_protocol_build_text_payload")]
    private static extern int NativeBuildTextPayload(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string msgId,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string text,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string? replyToId,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string? replyToSender,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string? replyToText,
        byte[] outBuf,
        UIntPtr outBufMax,
        out UIntPtr outLen);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, EntryPoint = "prime_protocol_build_reaction_payload")]
    private static extern int NativeBuildReactionPayload(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string msgId,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string? reaction,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string authorLogin,
        byte[] outBuf,
        UIntPtr outBufMax,
        out UIntPtr outLen);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, EntryPoint = "prime_protocol_build_edit_payload")]
    private static extern int NativeBuildEditPayload(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string msgId,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string newText,
        byte[] outBuf,
        UIntPtr outBufMax,
        out UIntPtr outLen);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, EntryPoint = "prime_protocol_build_handshake_payload")]
    private static extern int NativeBuildHandshakePayload(
        [MarshalAs(UnmanagedType.LPUTF8Str)] string displayName,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string username,
        int isAck,
        byte[] outBuf,
        UIntPtr outBufMax,
        out UIntPtr outLen);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, EntryPoint = "prime_protocol_parse_handshake_payload")]
    private static extern int NativeParseHandshakePayload(
        byte[] payload,
        UIntPtr payloadLen,
        byte[] outName,
        UIntPtr outNameMax,
        byte[] outLogin,
        UIntPtr outLoginMax,
        byte[] outPresence,
        UIntPtr outPresenceMax,
        out int outIsAck);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, EntryPoint = "prime_protocol_parse_handshake_ex")]
    private static extern int NativeParseHandshakeEx(
        byte[] payload,
        UIntPtr payloadLen,
        byte[] outName,
        UIntPtr outNameMax,
        byte[] outLogin,
        UIntPtr outLoginMax,
        byte[] outPresence,
        UIntPtr outPresenceMax,
        byte[] outPlatform,
        UIntPtr outPlatformMax,
        out int outVersion,
        out int outIsAck);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, EntryPoint = "prime_protocol_parse_photo_meta")]
    private static extern int NativeParsePhotoMeta(
        byte[] payload,
        UIntPtr payloadLen,
        byte[] outMsgId,
        UIntPtr outMsgIdMax,
        byte[] outCaption,
        UIntPtr outCaptionMax,
        out int outIsCollage,
        out UIntPtr outPhotoOffset,
        out UIntPtr outPhotoLen);

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, EntryPoint = "prime_protocol_parse_file_header")]
    private static extern int NativeParseFileHeader(
        byte[] payload,
        UIntPtr payloadLen,
        byte[] outMsgId,
        UIntPtr outMsgIdMax,
        byte[] outFileName,
        UIntPtr outFileNameMax,
        byte[] outDuration,
        UIntPtr outDurationMax,
        out int outIsVoice,
        byte[] outCaption,
        UIntPtr outCaptionMax,
        out UIntPtr outFileOffset,
        out UIntPtr outFileLen);

    public static bool IsAvailable { get; }
    public static string Version { get; } = "Managed Core";

    static PrimeNativeCore()
    {
        try
        {
            if (NativeIsHealthy() == 1)
            {
                IntPtr verPtr = NativeVersion();
                Version = Marshal.PtrToStringUTF8(verPtr) ?? "1.0.0-rust-native";
                IsAvailable = true;
                App.Log($"[PrimeNativeCore] High-performance Rust native core active: {Version}");
                return;
            }
        }
        catch (Exception ex)
        {
            App.Log($"[PrimeNativeCore] Rust native core not present or fallback active: {ex.Message}");
        }

        IsAvailable = false;
    }

    private static string ReadNullTerminatedUtf8(byte[] buffer)
    {
        int len = Array.IndexOf(buffer, (byte)0);
        if (len < 0) len = buffer.Length;
        return Encoding.UTF8.GetString(buffer, 0, len);
    }

    // CP1251 0x80..0xFF Unicode mapping for lossless recovery of UTF-8 text previously decoded via CharSet.Ansi
    private static readonly string Cp1251HighTable =
        "\u0402\u0403\u201A\u0453\u201E\u2026\u2020\u2021\u20AC\u2030\u0409\u2039\u040A\u040C\u040B\u040F" +
        "\u0452\u2018\u2019\u201C\u201D\u2022\u2013\u2014\uFFFD\u2122\u0459\u203A\u045A\u045C\u045B\u045F" +
        "\u00A0\u040E\u045E\u0408\u00A4\u0490\u00A6\u00A7\u0401\u00A9\u0404\u00AB\u00AC\u00AD\u00AE\u0407" +
        "\u00B0\u00B1\u0406\u0456\u0491\u00B5\u00B6\u00B7\u0451\u2116\u0454\u00BB\u0458\u0405\u0455\u0457" +
        "АБВГДЕЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯабвгдежзийклмнопрстуфхцчшщъыьэюя";

    /// <summary>
    /// Recovers UTF-8 strings that were previously corrupted by Windows-1251 ANSI P/Invoke marshaling.
    /// Safe no-op for valid Russian/English strings.
    /// </summary>
    public static string RepairUtf8Mojibake(string? text)
    {
        if (string.IsNullOrEmpty(text)) return text ?? string.Empty;

        // Fast check: corrupted UTF-8 Cyrillic/Emoji in CP1251 almost always contains 'Р', 'С', or 'р'.
        if (text.IndexOfAny(['Р', 'С', 'р', 'в', 'Ð', 'Ñ']) < 0)
            return text;

        byte[] raw = new byte[text.Length];
        bool hasHigh = false;
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (ch < 0x80)
            {
                raw[i] = (byte)ch;
            }
            else
            {
                int idx = Cp1251HighTable.IndexOf(ch);
                if (idx < 0 || idx == 0x18) // Not in CP1251 (except unmapped 0x98)
                    return text;
                raw[i] = (byte)(0x80 + idx);
                hasHigh = true;
            }
        }

        if (!hasHigh) return text;

        try
        {
            var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
            string recovered = strictUtf8.GetString(raw);
            if (recovered.Length < text.Length && !recovered.Contains('\uFFFD'))
            {
                return recovered;
            }
        }
        catch
        {
            // Not valid UTF-8 when reinterpreted from CP1251 bytes; keep original.
        }

        return text;
    }

    public static byte[] DeriveKey(string passphrase)
    {
        if (IsAvailable)
        {
            try
            {
                byte[] key = new byte[32];
                if (NativeDeriveKey(passphrase, key) == 0)
                {
                    return key;
                }
            }
            catch { }
        }

        using var sha = System.Security.Cryptography.SHA256.Create();
        return sha.ComputeHash(Encoding.UTF8.GetBytes(passphrase));
    }

    public static byte[]? EncryptAesGcm(byte[] plaintext, byte[] key)
    {
        if (plaintext == null || key == null || key.Length != 32) return null;

        if (IsAvailable)
        {
            try
            {
                int maxOut = plaintext.Length + 48;
                byte[] outBuf = new byte[maxOut];
                if (NativeEncrypt(plaintext, (UIntPtr)plaintext.Length, key, outBuf, (UIntPtr)maxOut, out UIntPtr written) == 0)
                {
                    byte[] result = new byte[(int)written];
                    Buffer.BlockCopy(outBuf, 0, result, 0, (int)written);
                    return result;
                }
            }
            catch { }
        }

        // Managed fallback
        try
        {
            byte[] nonce = new byte[12];
            System.Security.Cryptography.RandomNumberGenerator.Fill(nonce);
            byte[] ciphertext = new byte[plaintext.Length];
            byte[] tag = new byte[16];

            using var aes = new System.Security.Cryptography.AesGcm(key, 16);
            aes.Encrypt(nonce, plaintext, ciphertext, tag);

            byte[] full = new byte[12 + ciphertext.Length + 16];
            Buffer.BlockCopy(nonce, 0, full, 0, 12);
            Buffer.BlockCopy(ciphertext, 0, full, 12, ciphertext.Length);
            Buffer.BlockCopy(tag, 0, full, 12 + ciphertext.Length, 16);
            return full;
        }
        catch
        {
            return null;
        }
    }

    public static byte[]? DecryptAesGcm(byte[] ciphertextWithNonce, byte[] key)
    {
        if (ciphertextWithNonce == null || ciphertextWithNonce.Length < 28 || key == null || key.Length != 32)
            return null;

        if (IsAvailable)
        {
            try
            {
                byte[] outBuf = new byte[ciphertextWithNonce.Length];
                if (NativeDecrypt(ciphertextWithNonce, (UIntPtr)ciphertextWithNonce.Length, key, outBuf, (UIntPtr)outBuf.Length, out UIntPtr written) == 0)
                {
                    byte[] result = new byte[(int)written];
                    Buffer.BlockCopy(outBuf, 0, result, 0, (int)written);
                    return result;
                }
            }
            catch { }
        }

        // Managed fallback
        try
        {
            byte[] nonce = new byte[12];
            Buffer.BlockCopy(ciphertextWithNonce, 0, nonce, 0, 12);
            int dataLen = ciphertextWithNonce.Length - 12 - 16;
            byte[] cipherOnly = new byte[dataLen];
            Buffer.BlockCopy(ciphertextWithNonce, 12, cipherOnly, 0, dataLen);
            byte[] tag = new byte[16];
            Buffer.BlockCopy(ciphertextWithNonce, ciphertextWithNonce.Length - 16, tag, 0, 16);

            byte[] plain = new byte[dataLen];
            using var aes = new System.Security.Cryptography.AesGcm(key, 16);
            aes.Decrypt(nonce, cipherOnly, tag, plain);
            return plain;
        }
        catch
        {
            return null;
        }
    }

    public static string HashBlake3(byte[] data)
    {
        if (data == null || data.Length == 0) return string.Empty;

        if (IsAvailable)
        {
            try
            {
                byte[] buf = new byte[128];
                if (NativeHashBlake3(data, (UIntPtr)data.Length, buf, (UIntPtr)buf.Length) == 0)
                {
                    return ReadNullTerminatedUtf8(buf);
                }
            }
            catch { }
        }

        // Fallback to SHA256 hex
        using var sha = System.Security.Cryptography.SHA256.Create();
        byte[] hash = sha.ComputeHash(data);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static byte[] BuildPacketFrame(byte packetType, byte[] payload)
    {
        int pLen = payload?.Length ?? 0;

        if (IsAvailable)
        {
            try
            {
                int maxFrame = 5 + pLen;
                byte[] frame = new byte[maxFrame];
                if (NativeBuildFrame(packetType, payload, (UIntPtr)pLen, frame, (UIntPtr)maxFrame, out UIntPtr written) == 0)
                {
                    return frame;
                }
            }
            catch { }
        }

        // Managed fallback: 1B Type + 4B Big-Endian Length + Payload
        byte[] f = new byte[5 + pLen];
        f[0] = packetType;
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(f.AsSpan(1, 4), pLen);
        if (pLen > 0 && payload != null)
        {
            Buffer.BlockCopy(payload, 0, f, 5, pLen);
        }
        return f;
    }

    public static bool ParsePacketHeader(byte[] header5, out byte packetType, out int length)
    {
        packetType = 0;
        length = 0;
        if (header5 == null || header5.Length < 5) return false;

        if (IsAvailable)
        {
            try
            {
                if (NativeParseHeader(header5, out byte pType, out uint pLen) == 0)
                {
                    packetType = pType;
                    length = (int)pLen;
                    return true;
                }
            }
            catch { }
        }

        // Managed fallback
        packetType = header5[0];
        length = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(header5.AsSpan(1, 4));
        return true;
    }

    public static string AnonymizePeerId(string rawHardwareId)
    {
        if (string.IsNullOrWhiteSpace(rawHardwareId)) return "peer_unknown";

        if (IsAvailable)
        {
            try
            {
                byte[] buf = new byte[64];
                if (NativeAnonymizePeerId(rawHardwareId, buf, (UIntPtr)buf.Length) == 0)
                {
                    return ReadNullTerminatedUtf8(buf);
                }
            }
            catch { }
        }

        // Managed fallback
        using var sha = System.Security.Cryptography.SHA256.Create();
        byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(rawHardwareId.Trim().ToUpperInvariant()));
        string hex = Convert.ToHexString(hash).ToLowerInvariant();
        return $"peer_{hex[..Math.Min(8, hex.Length)]}";
    }

    public static bool IsHardwareIdentifier(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return false;

        if (IsAvailable)
        {
            try
            {
                return NativeIsHardwareIdentifier(id) == 1;
            }
            catch { }
        }

        return id.StartsWith("Bluetooth#", StringComparison.OrdinalIgnoreCase) ||
               id.StartsWith("peer_", StringComparison.OrdinalIgnoreCase) ||
               System.Text.RegularExpressions.Regex.IsMatch(id, @"^([0-9A-Fa-f]{2}[:-]){5}([0-9A-Fa-f]{2})$") ||
               System.Text.RegularExpressions.Regex.IsMatch(id, @"^\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3}");
    }

    public static bool IsClientInitiator(string localName, string remoteName)
    {
        if (IsAvailable)
        {
            try
            {
                return NativeIsClientInitiator(localName ?? string.Empty, remoteName ?? string.Empty) == 1;
            }
            catch { }
        }

        if (string.IsNullOrWhiteSpace(localName) || string.IsNullOrWhiteSpace(remoteName)) return true;
        string loc = localName.Trim().ToUpperInvariant();
        string rem = remoteName.Trim().ToUpperInvariant();
        int comp = string.Compare(loc, rem, StringComparison.Ordinal);
        if (comp != 0) return comp > 0;

        int hLoc = 0;
        for (int i = 0; i < loc.Length; i++) hLoc = unchecked(31 * hLoc + loc[i]);
        int hRem = 0;
        for (int i = 0; i < rem.Length; i++) hRem = unchecked(31 * hRem + rem[i]);
        return hLoc >= hRem;
    }

    public static byte[] BuildTextPayload(string msgId, string text, string? replyToId = null, string? replyToSender = null, string? replyToText = null)
    {
        if (IsAvailable)
        {
            try
            {
                int maxBuf = (msgId?.Length ?? 0) + (text?.Length ?? 0) + (replyToId?.Length ?? 0) + (replyToSender?.Length ?? 0) + (replyToText?.Length ?? 0) + 128;
                maxBuf = Math.Max(maxBuf, 256) * 4;
                byte[] outBuf = new byte[maxBuf];
                if (NativeBuildTextPayload(msgId ?? "", text ?? "", replyToId, replyToSender, replyToText, outBuf, (UIntPtr)maxBuf, out UIntPtr written) == 0)
                {
                    byte[] res = new byte[(int)written];
                    Buffer.BlockCopy(outBuf, 0, res, 0, (int)written);
                    return res;
                }
            }
            catch { }
        }

        var sb = new StringBuilder();
        sb.Append(msgId).Append(":::").Append(text);
        if (!string.IsNullOrEmpty(replyToId))
        {
            sb.Append(":::REPLY:::")
              .Append(replyToId).Append(":::")
              .Append(replyToSender ?? "").Append(":::")
              .Append(replyToText ?? "");
        }
        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    public static byte[] BuildReactionPayload(string msgId, string? reaction, string authorLogin)
    {
        if (IsAvailable)
        {
            try
            {
                int maxBuf = (msgId?.Length ?? 0) + (reaction?.Length ?? 0) + (authorLogin?.Length ?? 0) + 64;
                maxBuf = Math.Max(maxBuf, 128) * 4;
                byte[] outBuf = new byte[maxBuf];
                if (NativeBuildReactionPayload(msgId ?? "", reaction, authorLogin ?? "", outBuf, (UIntPtr)maxBuf, out UIntPtr written) == 0)
                {
                    byte[] res = new byte[(int)written];
                    Buffer.BlockCopy(outBuf, 0, res, 0, (int)written);
                    return res;
                }
            }
            catch { }
        }

        string rx = string.IsNullOrWhiteSpace(reaction) ? "REMOVE" : reaction;
        return Encoding.UTF8.GetBytes($"{msgId}:::{rx}:::{authorLogin}");
    }

    public static byte[] BuildEditPayload(string msgId, string newText)
    {
        if (IsAvailable)
        {
            try
            {
                int maxBuf = (msgId?.Length ?? 0) + (newText?.Length ?? 0) + 32;
                maxBuf = Math.Max(maxBuf, 128) * 4;
                byte[] outBuf = new byte[maxBuf];
                if (NativeBuildEditPayload(msgId ?? "", newText ?? "", outBuf, (UIntPtr)maxBuf, out UIntPtr written) == 0)
                {
                    byte[] res = new byte[(int)written];
                    Buffer.BlockCopy(outBuf, 0, res, 0, (int)written);
                    return res;
                }
            }
            catch { }
        }

        return Encoding.UTF8.GetBytes($"{msgId}:::{newText}");
    }

    public static byte[] BuildHandshakePayload(string displayName, string username, bool isAck = false)
    {
        if (IsAvailable)
        {
            try
            {
                int maxBuf = (displayName?.Length ?? 0) + (username?.Length ?? 0) + 256;
                byte[] outBuf = new byte[maxBuf * 4];
                if (NativeBuildHandshakePayload(displayName ?? "", username ?? "", isAck ? 1 : 0, outBuf, (UIntPtr)outBuf.Length, out UIntPtr written) == 0)
                {
                    byte[] res = new byte[(int)written];
                    Buffer.BlockCopy(outBuf, 0, res, 0, (int)written);
                    return res;
                }
            }
            catch { }
        }

        string prefix = isAck ? "HANDSHAKE_ACK:" : "HANDSHAKE:";
        string content = $"{prefix}name={displayName};login={username};version=100;features=vn;presence=ONLINE;device=pc;platform=desktop";
        return Encoding.UTF8.GetBytes(content);
    }

    public static bool TryParseHandshake(byte[] payload, out string? displayName, out string? username, out string? presence, out bool isAck)
    {
        displayName = null;
        username = null;
        presence = null;
        isAck = false;
        if (payload == null || payload.Length == 0) return false;

        if (IsAvailable)
        {
            try
            {
                byte[] bufName = new byte[512];
                byte[] bufLogin = new byte[512];
                byte[] bufPres = new byte[64];
                if (NativeParseHandshakePayload(payload, (UIntPtr)payload.Length, bufName, (UIntPtr)bufName.Length, bufLogin, (UIntPtr)bufLogin.Length, bufPres, (UIntPtr)bufPres.Length, out int ackVal) == 0)
                {
                    displayName = ReadNullTerminatedUtf8(bufName);
                    username = ReadNullTerminatedUtf8(bufLogin);
                    presence = ReadNullTerminatedUtf8(bufPres);
                    isAck = ackVal == 1;
                    return true;
                }
            }
            catch { }
        }

        return false;
    }

    public static bool TryParseHandshakeEx(byte[] payload, out string? displayName, out string? username, out string? presence, out string? platform, out int version, out bool isAck)
    {
        displayName = null;
        username = null;
        presence = null;
        platform = "unknown";
        version = 1;
        isAck = false;
        if (payload == null || payload.Length == 0) return false;

        if (IsAvailable)
        {
            try
            {
                byte[] bufName = new byte[512];
                byte[] bufLogin = new byte[512];
                byte[] bufPres = new byte[64];
                byte[] bufPlat = new byte[64];
                if (NativeParseHandshakeEx(payload, (UIntPtr)payload.Length, bufName, (UIntPtr)bufName.Length, bufLogin, (UIntPtr)bufLogin.Length, bufPres, (UIntPtr)bufPres.Length, bufPlat, (UIntPtr)bufPlat.Length, out int verVal, out int ackVal) == 0)
                {
                    displayName = ReadNullTerminatedUtf8(bufName);
                    username = ReadNullTerminatedUtf8(bufLogin);
                    presence = ReadNullTerminatedUtf8(bufPres);
                    platform = ReadNullTerminatedUtf8(bufPlat);
                    version = verVal;
                    isAck = ackVal == 1;
                    return true;
                }
            }
            catch { }
        }

        try
        {
            string text = Encoding.UTF8.GetString(payload);
            isAck = text.StartsWith("HANDSHAKE_ACK:", StringComparison.OrdinalIgnoreCase);
            string prefix = isAck ? "HANDSHAKE_ACK:" : "HANDSHAKE:";
            if (!text.StartsWith("HANDSHAKE:", StringComparison.OrdinalIgnoreCase) && !text.StartsWith("HANDSHAKE_ACK:", StringComparison.OrdinalIgnoreCase))
                return false;

            string data = text.Substring(prefix.Length).Trim();
            if (data.Contains("login=") || data.Contains("name=") || data.Contains("presence=") || data.Contains("platform="))
            {
                foreach (var part in data.Split(';'))
                {
                    var p = part.Trim();
                    if (p.StartsWith("name=")) displayName = p.Substring(5).Trim();
                    else if (p.StartsWith("login=")) username = p.Substring(6).Trim();
                    else if (p.StartsWith("presence=")) presence = p.Substring(9).Trim();
                    else if (p.StartsWith("platform=")) platform = p.Substring(9).Trim();
                    else if (p.StartsWith("device=")) { if (p.Substring(7).Trim().Equals("pc", StringComparison.OrdinalIgnoreCase)) platform = "desktop"; }
                    else if (p.StartsWith("version=")) { if (int.TryParse(p.Substring(8).Trim(), out int v)) version = v; }
                }
            }
            else
            {
                displayName = data;
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryParsePhotoMeta(byte[] payload, out string msgId, out string caption, out bool isCollage, out int photoOffset, out int photoLen)
    {
        msgId = string.Empty;
        caption = string.Empty;
        isCollage = false;
        photoOffset = 0;
        photoLen = 0;
        if (payload == null || payload.Length == 0) return false;

        if (IsAvailable)
        {
            try
            {
                byte[] bufId = new byte[128];
                byte[] bufCap = new byte[2048];
                if (NativeParsePhotoMeta(payload, (UIntPtr)payload.Length, bufId, (UIntPtr)bufId.Length, bufCap, (UIntPtr)bufCap.Length, out int colVal, out UIntPtr pOffset, out UIntPtr pLen) == 0)
                {
                    msgId = ReadNullTerminatedUtf8(bufId);
                    caption = ReadNullTerminatedUtf8(bufCap);
                    isCollage = colVal == 1;
                    photoOffset = (int)pOffset;
                    photoLen = (int)pLen;
                    return true;
                }
            }
            catch { }
        }

        return false;
    }

    public static bool TryParseFileHeader(byte[] payload, out string msgId, out string fileName, out string duration, out bool isVoice, out string caption, out int fileOffset, out int fileLen)
    {
        msgId = string.Empty;
        fileName = "file.bin";
        duration = "00:00";
        isVoice = false;
        caption = string.Empty;
        fileOffset = 0;
        fileLen = 0;
        if (payload == null || payload.Length == 0) return false;

        if (IsAvailable)
        {
            try
            {
                byte[] bufId = new byte[128];
                byte[] bufName = new byte[512];
                byte[] bufDur = new byte[64];
                byte[] bufCap = new byte[2048];
                if (NativeParseFileHeader(payload, (UIntPtr)payload.Length, bufId, (UIntPtr)bufId.Length, bufName, (UIntPtr)bufName.Length, bufDur, (UIntPtr)bufDur.Length, out int voiceVal, bufCap, (UIntPtr)bufCap.Length, out UIntPtr fOffset, out UIntPtr fLen) == 0)
                {
                    msgId = ReadNullTerminatedUtf8(bufId);
                    fileName = ReadNullTerminatedUtf8(bufName);
                    duration = ReadNullTerminatedUtf8(bufDur);
                    isVoice = voiceVal == 1;
                    caption = ReadNullTerminatedUtf8(bufCap);
                    fileOffset = (int)fOffset;
                    fileLen = (int)fLen;
                    return true;
                }
            }
            catch { }
        }

        return false;
    }
}
