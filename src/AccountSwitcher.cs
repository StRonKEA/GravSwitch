// GravSwitch çekirdeği — Antigravity hesap takası, doğrulama ve atomik profil depolama.
// .NET Framework 4.x / C# 5 uyumlu (Windows'un yerleşik csc.exe'si ile derlenir).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace GravSwitch
{
    public sealed class OpResult
    {
        public bool Ok;
        public bool Warning;
        public readonly StringBuilder Log = new StringBuilder();

        public static OpResult Fail(string message)
        {
            OpResult result = new OpResult();
            result.Log.AppendLine(message);
            return result;
        }
    }

    public sealed class BlobValidation
    {
        public string Error;
        public string Warning;
        public string Email;
        public bool HasAccessToken;
        public bool HasRefreshToken;

        public bool IsValid
        {
            get { return Error == null; }
        }
    }

    public enum ProfileHealth
    {
        Ready,
        MissingRefreshToken,
        MissingCredential,
        Corrupted
    }

    public sealed class ProfileInfo
    {
        public string FolderName;
        public string Email;
        public ProfileHealth Health;
        public string Detail;
        public DateTime? SavedAtUtc;
    }

    internal sealed class CredCandidate
    {
        public string TargetName;
        public long LastWrittenTicks;
    }

    internal interface ICredentialStore
    {
        string TargetName { get; }
        byte[] ReadBlob();
        bool WriteBlob(byte[] blob, out int win32Error);
    }

    internal sealed class WinCredStore : ICredentialStore
    {
        public const string UnifiedTarget = "gemini:antigravity-unified";
        public const string LegacyTarget = "gemini:antigravity";
        private const string TargetFilter = "gemini:antigravity*";

        private const uint CredTypeGeneric = 1;
        private const uint CredPersistLocalMachine = 2;
        private const uint CredWriteAllowedFlagsMask = 0x6u;

        private string lastResolvedTarget = UnifiedTarget;

        public string TargetName
        {
            get { return lastResolvedTarget; }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct CREDENTIAL
        {
            public uint Flags;
            public uint Type;
            public string TargetName;
            public string Comment;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
            public uint CredentialBlobSize;
            public IntPtr CredentialBlob;
            public uint Persist;
            public uint AttributeCount;
            public IntPtr Attributes;
            public string TargetAlias;
            public string UserName;
        }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredReadW(string target, uint type, uint flags, out IntPtr credential);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredWriteW(ref CREDENTIAL credential, uint flags);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredEnumerateW(string filter, uint flags, out uint count, out IntPtr credentials);

        [DllImport("advapi32.dll")]
        private static extern void CredFree(IntPtr credential);

        private static long FileTimeToTicks(System.Runtime.InteropServices.ComTypes.FILETIME ft)
        {
            return (((long)ft.dwHighDateTime) << 32) | (uint)ft.dwLowDateTime;
        }

        private static int TargetPriority(string targetName)
        {
            if (string.Equals(targetName, UnifiedTarget, StringComparison.OrdinalIgnoreCase))
                return 2;
            if (string.Equals(targetName, LegacyTarget, StringComparison.OrdinalIgnoreCase))
                return 1;
            return 0;
        }

        internal static string SelectBestTarget(List<CredCandidate> candidates)
        {
            CredCandidate best = null;
            if (candidates != null)
            {
                foreach (CredCandidate c in candidates)
                {
                    if (c == null || string.IsNullOrEmpty(c.TargetName) ||
                        !c.TargetName.StartsWith("gemini:antigravity", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (best == null ||
                        c.LastWrittenTicks > best.LastWrittenTicks ||
                        (c.LastWrittenTicks == best.LastWrittenTicks &&
                         TargetPriority(c.TargetName) > TargetPriority(best.TargetName)))
                    {
                        best = c;
                    }
                }
            }

            return best != null ? best.TargetName : UnifiedTarget;
        }

        internal static string DefaultUserNameForTarget(string targetName)
        {
            if (!string.IsNullOrEmpty(targetName) &&
                targetName.StartsWith("gemini:", StringComparison.OrdinalIgnoreCase) &&
                targetName.Length > 7)
            {
                return targetName.Substring(7);
            }
            return "antigravity-unified";
        }

        private bool TryReadCredential(string target, out CREDENTIAL cred, bool readBytes, out byte[] blob)
        {
            cred = new CREDENTIAL();
            blob = null;
            IntPtr ptr;
            if (!CredReadW(target, CredTypeGeneric, 0, out ptr))
                return false;
            try
            {
                cred = (CREDENTIAL)Marshal.PtrToStructure(ptr, typeof(CREDENTIAL));
                if (readBytes)
                {
                    if (cred.CredentialBlobSize > 0 && cred.CredentialBlob == IntPtr.Zero)
                        return false;
                    blob = new byte[(int)cred.CredentialBlobSize];
                    if (blob.Length > 0)
                        Marshal.Copy(cred.CredentialBlob, blob, 0, blob.Length);
                }
                return true;
            }
            finally
            {
                CredFree(ptr);
            }
        }

        private string ResolveActiveTarget()
        {
            uint count;
            IntPtr arrayPtr;
            if (CredEnumerateW(TargetFilter, 0, out count, out arrayPtr))
            {
                try
                {
                    List<CredCandidate> candidates = new List<CredCandidate>((int)count);
                    for (int i = 0; i < (int)count; i++)
                    {
                        IntPtr credPtr = Marshal.ReadIntPtr(arrayPtr, i * IntPtr.Size);
                        if (credPtr == IntPtr.Zero)
                            continue;
                        CREDENTIAL cred = (CREDENTIAL)Marshal.PtrToStructure(credPtr, typeof(CREDENTIAL));
                        if (cred.Type != CredTypeGeneric)
                            continue;

                        CredCandidate candidate = new CredCandidate();
                        candidate.TargetName = cred.TargetName;
                        candidate.LastWrittenTicks = FileTimeToTicks(cred.LastWritten);
                        candidates.Add(candidate);
                    }

                    lastResolvedTarget = SelectBestTarget(candidates);
                    return lastResolvedTarget;
                }
                finally
                {
                    CredFree(arrayPtr);
                }
            }

            CREDENTIAL existing;
            byte[] unused;
            if (TryReadCredential(UnifiedTarget, out existing, false, out unused))
                lastResolvedTarget = UnifiedTarget;
            else if (TryReadCredential(LegacyTarget, out existing, false, out unused))
                lastResolvedTarget = LegacyTarget;
            else
                lastResolvedTarget = UnifiedTarget;

            return lastResolvedTarget;
        }

        public byte[] ReadBlob()
        {
            string target = ResolveActiveTarget();
            CREDENTIAL unused;
            byte[] blob;
            return TryReadCredential(target, out unused, true, out blob) ? blob : null;
        }

        public bool WriteBlob(byte[] blob, out int win32Error)
        {
            win32Error = 0;
            if (blob == null)
                return false;

            string target = ResolveActiveTarget();
            IntPtr ptr = blob.Length > 0 ? Marshal.AllocHGlobal(blob.Length) : IntPtr.Zero;
            try
            {
                if (blob.Length > 0)
                    Marshal.Copy(blob, 0, ptr, blob.Length);

                CREDENTIAL existing;
                byte[] unused;
                bool hasExisting = TryReadCredential(target, out existing, false, out unused);

                CREDENTIAL cred = new CREDENTIAL();
                cred.Flags = hasExisting ? (existing.Flags & CredWriteAllowedFlagsMask) : 0u;
                cred.Type = CredTypeGeneric;
                cred.TargetName = target;
                cred.Comment = hasExisting ? existing.Comment : null;
                cred.UserName = hasExisting && !string.IsNullOrEmpty(existing.UserName)
                    ? existing.UserName
                    : DefaultUserNameForTarget(target);
                cred.CredentialBlobSize = (uint)blob.Length;
                cred.CredentialBlob = ptr;
                cred.Persist = (hasExisting && existing.Persist != 0)
                    ? existing.Persist
                    : CredPersistLocalMachine;

                if (!CredWriteW(ref cred, 0))
                {
                    win32Error = Marshal.GetLastWin32Error();
                    return false;
                }
                return true;
            }
            finally
            {
                if (ptr != IntPtr.Zero)
                    Marshal.FreeHGlobal(ptr);
            }
        }
    }

    internal static class AccountSwitcher
    {
        public static readonly string GeminiDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".gemini");

        // Profiller exe'nin yanında tutulur; exe'yi taşırsan hesaplar da taşınır.
        public static readonly string AppDir =
            Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory);
        public static readonly string ProfilesDir = Path.Combine(AppDir, "auth_profiles");
        public const string DefaultCredTarget = WinCredStore.UnifiedTarget;

        private const int MaxCredentialBlobSize = 5 * 512; // CRED_MAX_CREDENTIAL_BLOB_SIZE

        private static readonly object OpLock = new object();
        private static readonly string[] SessionJsonFiles = { "google_accounts.json", "oauth_creds.json" };
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);
        private static readonly UTF8Encoding PlainUtf8 = new UTF8Encoding(false);
        private static readonly ICredentialStore DefaultCredStore = new WinCredStore();
        private static readonly IProcessController DefaultProcessController = new WinProcessController();

        private sealed class FileBackup
        {
            public string Path;
            public byte[] Content;
        }

        // ── Kimlik bilgisi & JSON ───────────────────────────────────────────
        private static bool BlobsEqual(byte[] first, byte[] second)
        {
            if (first == null || second == null || first.Length != second.Length)
                return false;
            for (int i = 0; i < first.Length; i++)
            {
                if (first[i] != second[i])
                    return false;
            }
            return true;
        }

        private static string BlobText(byte[] blob)
        {
            if (blob == null)
                return null;
            try
            {
                return StrictUtf8.GetString(blob);
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        private static bool TryReadJsonStringLiteral(string json, ref int index, out string value)
        {
            value = null;
            if (index >= json.Length || json[index] != '"')
                return false;

            index++;
            StringBuilder sb = new StringBuilder();
            while (index < json.Length)
            {
                char ch = json[index++];
                if (ch == '"')
                {
                    value = sb.ToString();
                    return true;
                }
                if (ch == '\\')
                {
                    if (index >= json.Length)
                        return false;
                    char esc = json[index++];
                    switch (esc)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (index + 4 > json.Length)
                                return false;
                            int code;
                            if (!int.TryParse(json.Substring(index, 4),
                                              NumberStyles.HexNumber,
                                              CultureInfo.InvariantCulture,
                                              out code))
                            {
                                return false;
                            }
                            sb.Append((char)code);
                            index += 4;
                            break;
                        default:
                            sb.Append(esc);
                            break;
                    }
                }
                else
                {
                    sb.Append(ch);
                }
            }
            return false;
        }

        private static void SkipWhitespace(string text, ref int index)
        {
            while (index < text.Length && char.IsWhiteSpace(text[index]))
                index++;
        }

        private static bool TryReadNextStringPair(string json, ref int index, out string key, out string val)
        {
            key = null;
            val = null;
            while (index < json.Length)
            {
                if (json[index] != '"')
                {
                    index++;
                    continue;
                }

                string token;
                if (!TryReadJsonStringLiteral(json, ref index, out token))
                    return false;

                SkipWhitespace(json, ref index);
                if (index < json.Length && json[index] == ':')
                {
                    index++;
                    SkipWhitespace(json, ref index);
                    if (index < json.Length && json[index] == '"')
                    {
                        string found;
                        if (!TryReadJsonStringLiteral(json, ref index, out found))
                            return false;
                        key = token;
                        val = found;
                        return true;
                    }
                }
            }
            return false;
        }

        internal static string JsonString(string json, string key)
        {
            if (string.IsNullOrEmpty(json) || string.IsNullOrEmpty(key))
                return null;

            int i = 0;
            string foundKey;
            string foundVal;
            while (TryReadNextStringPair(json, ref i, out foundKey, out foundVal))
            {
                if (string.Equals(foundKey, key, StringComparison.Ordinal))
                    return foundVal;
            }
            return null;
        }

        private static void ExtractBlobFields(
            string json,
            out string email,
            out bool hasAccess,
            out bool hasRefresh)
        {
            email = null;
            hasAccess = false;
            hasRefresh = false;

            int i = 0;
            string foundKey;
            string foundVal;
            while (TryReadNextStringPair(json, ref i, out foundKey, out foundVal))
            {
                if (email == null &&
                    string.Equals(foundKey, "id_token_email", StringComparison.Ordinal) &&
                    !string.IsNullOrEmpty(foundVal))
                {
                    email = foundVal;
                }
                else if (!hasAccess &&
                         string.Equals(foundKey, "access_token", StringComparison.Ordinal) &&
                         !string.IsNullOrEmpty(foundVal))
                {
                    hasAccess = true;
                }
                else if (!hasRefresh &&
                         string.Equals(foundKey, "refresh_token", StringComparison.Ordinal) &&
                         !string.IsNullOrEmpty(foundVal))
                {
                    hasRefresh = true;
                }

                if (email != null && hasAccess && hasRefresh)
                    break;
            }
        }

        public static bool IsValidEmail(string email)
        {
            if (string.IsNullOrEmpty(email))
                return false;

            email = email.Trim();
            if (email.Length == 0)
                return false;

            int at = -1;
            for (int i = 0; i < email.Length; i++)
            {
                char c = email[i];
                if (char.IsWhiteSpace(c) || char.IsControl(c))
                    return false;
                if (c == '@')
                {
                    if (at >= 0)
                        return false;
                    at = i;
                }
            }

            if (at <= 0 || at >= email.Length - 1)
                return false;

            int firstDot = email.IndexOf('.', at + 1);
            int lastDot = email.LastIndexOf('.');
            return firstDot > at + 1 && lastDot < email.Length - 1;
        }

        public static string GetActiveEmail()
        {
            return GetActiveEmail(GeminiDir, DefaultCredStore);
        }

        internal static string GetActiveEmail(string geminiDir, ICredentialStore credStore)
        {
            byte[] blob = credStore.ReadBlob();
            if (blob != null)
            {
                string email = JsonString(BlobText(blob), "id_token_email");
                return IsValidEmail(email) ? email : null;
            }

            return ReadAccountsFileEmail(geminiDir);
        }

        private static string ReadAccountsFileEmail(string dir)
        {
            string accounts = Path.Combine(dir, "google_accounts.json");
            if (!File.Exists(accounts))
                return null;
            try
            {
                string email = JsonString(File.ReadAllText(accounts, Encoding.UTF8), "active");
                return IsValidEmail(email) ? email : null;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        // ── Atomik dosya yazımı ─────────────────────────────────────────────
        internal static void WriteBytesAtomic(string path, byte[] data, bool keepBackup)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            bool destExists = File.Exists(path);
            if (keepBackup && destExists)
            {
                try
                {
                    FileInfo info = new FileInfo(path);
                    if (info.Length == data.Length && BlobsEqual(File.ReadAllBytes(path), data))
                        return;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }

            string tempPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (FileStream fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    fs.Write(data, 0, data.Length);
                    fs.Flush(true);
                }

                if (destExists)
                {
                    string backupPath = keepBackup ? path + ".bak" : null;
                    File.Replace(tempPath, path, backupPath, true);
                }
                else
                {
                    File.Move(tempPath, path);
                }
            }
            catch
            {
                try
                {
                    if (File.Exists(tempPath))
                        File.Delete(tempPath);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                throw;
            }
        }

        internal static void WriteTextAtomic(string path, string content, bool keepBackup)
        {
            WriteBytesAtomic(path, PlainUtf8.GetBytes(content), keepBackup);
        }

        // ── Profiller ───────────────────────────────────────────────────────
        public static string[] ListProfiles()
        {
            return ListProfiles(ProfilesDir);
        }

        internal static string[] ListProfiles(string profilesDir)
        {
            if (!Directory.Exists(profilesDir))
                return new string[0];

            List<string> names = new List<string>();
            try
            {
                foreach (string dir in Directory.GetDirectories(profilesDir))
                {
                    string name = Path.GetFileName(dir);
                    if (!name.StartsWith("_", StringComparison.Ordinal) ||
                        File.Exists(Path.Combine(dir, "profile.json")) ||
                        File.Exists(Path.Combine(dir, "wincred.bin")))
                    {
                        names.Add(name);
                    }
                }
            }
            catch (IOException) { return new string[0]; }
            catch (UnauthorizedAccessException) { return new string[0]; }

            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names.ToArray();
        }

        private static DateTime? ParseSavedAtUtc(string savedAt)
        {
            if (string.IsNullOrEmpty(savedAt))
                return null;

            DateTime parsed;
            if (DateTime.TryParseExact(
                savedAt,
                "yyyy-MM-ddTHH:mm:ssZ",
                CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
                out parsed))
            {
                return parsed;
            }
            if (DateTime.TryParse(
                savedAt,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.RoundtripKind,
                out parsed))
            {
                return parsed;
            }
            return null;
        }

        private static void ReadProfileMetadata(string profileDir, out string email, out DateTime? savedAtUtc)
        {
            email = null;
            savedAtUtc = null;
            string meta = Path.Combine(profileDir, "profile.json");
            if (!File.Exists(meta))
                return;

            try
            {
                string json = File.ReadAllText(meta, Encoding.UTF8);
                int i = 0;
                string foundKey;
                string foundVal;
                while (TryReadNextStringPair(json, ref i, out foundKey, out foundVal))
                {
                    if (email == null &&
                        string.Equals(foundKey, "email", StringComparison.Ordinal) &&
                        IsValidEmail(foundVal))
                    {
                        email = foundVal;
                    }
                    else if (!savedAtUtc.HasValue &&
                             string.Equals(foundKey, "saved_at", StringComparison.Ordinal))
                    {
                        savedAtUtc = ParseSavedAtUtc(foundVal);
                    }

                    if (email != null && savedAtUtc.HasValue)
                        break;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static string ResolveProfileEmail(string profileDir, string profileName, string metaEmail)
        {
            if (!string.IsNullOrEmpty(metaEmail))
                return metaEmail;

            string accountsEmail = ReadAccountsFileEmail(profileDir);
            if (!string.IsNullOrEmpty(accountsEmail))
                return accountsEmail;

            int at = profileName.IndexOf("_at_", StringComparison.Ordinal);
            if (at > 0)
            {
                string user = profileName.Substring(0, at);
                string domain = profileName.Substring(at + 4).Replace('_', '.');
                return user + "@" + domain;
            }

            return profileName;
        }

        internal static string GetProfileEmail(string profilesDir, string profileName)
        {
            string profileDir = Path.Combine(profilesDir, profileName);
            string metaEmail;
            DateTime? unused;
            ReadProfileMetadata(profileDir, out metaEmail, out unused);
            return ResolveProfileEmail(profileDir, profileName, metaEmail);
        }

        public static ProfileInfo InspectProfile(string profileName)
        {
            return InspectProfile(ProfilesDir, profileName);
        }

        internal static ProfileInfo InspectProfile(string profilesDir, string profileName)
        {
            string profileDir = Path.Combine(profilesDir, profileName);
            string blobPath = Path.Combine(profileDir, "wincred.bin");

            string metaEmail;
            DateTime? savedAtUtc;
            ReadProfileMetadata(profileDir, out metaEmail, out savedAtUtc);

            if (!savedAtUtc.HasValue && File.Exists(blobPath))
            {
                try { savedAtUtc = File.GetLastWriteTimeUtc(blobPath); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }

            ProfileInfo info = new ProfileInfo();
            info.FolderName = profileName;
            info.Email = ResolveProfileEmail(profileDir, profileName, metaEmail);
            info.SavedAtUtc = savedAtUtc;

            if (!File.Exists(blobPath))
            {
                info.Health = ProfileHealth.MissingCredential;
                info.Detail = "wincred.bin eksik";
                return info;
            }

            try
            {
                byte[] blob = File.ReadAllBytes(blobPath);
                BlobValidation validation = InspectBlob(blob, info.Email);
                if (!validation.IsValid)
                {
                    info.Health = ProfileHealth.Corrupted;
                    info.Detail = validation.Error;
                }
                else if (!validation.HasRefreshToken)
                {
                    info.Health = ProfileHealth.MissingRefreshToken;
                    info.Detail = validation.Warning;
                }
                else
                {
                    info.Health = ProfileHealth.Ready;
                    info.Detail = "hazır";
                }
            }
            catch (Exception ex)
            {
                info.Health = ProfileHealth.Corrupted;
                info.Detail = ex.Message;
            }

            return info;
        }

        public static string SafeName(string email)
        {
            string safe = email.Replace("@", "_at_").Replace(".", "_");
            foreach (char invalid in Path.GetInvalidFileNameChars())
                safe = safe.Replace(invalid, '_');
            return safe;
        }

        private static string ShortHash(string value)
        {
            using (SHA1 sha = SHA1.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(value.ToLowerInvariant()));
                StringBuilder hex = new StringBuilder(8);
                for (int i = 0; i < 4; i++)
                    hex.Append(hash[i].ToString("x2"));
                return hex.ToString();
            }
        }

        internal static string ProfileFolderName(string profilesDir, string email)
        {
            string safe = SafeName(email);
            string profileDir = Path.Combine(profilesDir, safe);
            string stored;
            DateTime? unused;
            ReadProfileMetadata(profileDir, out stored, out unused);
            if (string.IsNullOrEmpty(stored))
                stored = ReadAccountsFileEmail(profileDir);

            if (!string.IsNullOrEmpty(stored) &&
                !string.Equals(stored, email, StringComparison.OrdinalIgnoreCase))
            {
                // a.b@c.com ile a_b@c.com aynı klasöre düşmesin.
                safe = safe + "_" + ShortHash(email);
            }
            return safe;
        }

        private static string EscapeJsonString(string value)
        {
            return value.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        private static void WriteProfileMetadata(string profileDir, string email)
        {
            string escaped = EscapeJsonString(email);
            string savedAt = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            string json = "{\"email\":\"" + escaped + "\",\"saved_at\":\"" + savedAt + "\"}";
            WriteTextAtomic(Path.Combine(profileDir, "profile.json"), json, false);
        }

        public static void RepairProfileMetadata(string activeEmail)
        {
            if (!IsValidEmail(activeEmail))
                return;

            string profileDir = Path.Combine(ProfilesDir, SafeName(activeEmail));
            if (!Directory.Exists(profileDir))
                return;

            string meta = Path.Combine(profileDir, "profile.json");
            if (File.Exists(meta))
                return;

            try { WriteProfileMetadata(profileDir, activeEmail); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public static OpResult SaveProfile(string emailOverride)
        {
            lock (OpLock)
            {
                return SaveProfile(ProfilesDir, GeminiDir, emailOverride, DefaultCredStore);
            }
        }

        internal static OpResult SaveProfile(
            string profilesDir,
            string geminiDir,
            string emailOverride,
            ICredentialStore credStore)
        {
            string email = string.IsNullOrEmpty(emailOverride)
                ? GetActiveEmail(geminiDir, credStore)
                : emailOverride.Trim();
            if (!IsValidEmail(email))
                return OpResult.Fail("Geçerli bir e-posta adresi gerekli.");

            byte[] blob = credStore.ReadBlob();
            if (blob == null)
                return OpResult.Fail("Credential Manager okunamadı; oturum kaydedilemedi.");

            BlobValidation validation = InspectBlob(blob, email);
            if (!validation.IsValid)
                return OpResult.Fail("Kimlik bilgisi geçersiz: " + validation.Error);

            OpResult result = new OpResult();
            if (validation.Warning != null)
            {
                result.Warning = true;
                result.Log.AppendLine("Uyarı: " + validation.Warning);
            }

            string target = null;
            bool created = false;
            try
            {
                target = Path.Combine(profilesDir, ProfileFolderName(profilesDir, email));
                created = !Directory.Exists(target);
                Directory.CreateDirectory(target);

                int copied = 0;
                foreach (string file in SessionJsonFiles)
                {
                    string source = Path.Combine(geminiDir, file);
                    if (File.Exists(source))
                    {
                        byte[] fileBytes = File.ReadAllBytes(source);
                        WriteBytesAtomic(Path.Combine(target, file), fileBytes, false);
                        copied++;
                        result.Log.AppendLine(file + " kopyalandı.");
                    }
                }

                WriteBytesAtomic(Path.Combine(target, "wincred.bin"), blob, true);
                copied++;
                result.Log.AppendLine("Credential Manager (" + credStore.TargetName + ") blob kaydedildi (" + blob.Length + " byte).");

                // Metadata en son yazılır; yarım kalan profil "hazır" görünmesin.
                WriteProfileMetadata(target, email);

                result.Ok = true;
                result.Log.AppendLine("Profil kaydedildi: " + email + " (" + copied + " dosya)");
                return result;
            }
            catch (Exception ex)
            {
                if (created && target != null)
                {
                    try { Directory.Delete(target, true); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                return OpResult.Fail("Profil kaydedilemedi: " + ex.Message);
            }
        }

        // ── Hesap değiştirme ────────────────────────────────────────────────
        public static OpResult SwitchProfile(string profileName, Action<string> onProgress)
        {
            lock (OpLock)
            {
                return SwitchProfile(
                    ProfilesDir,
                    GeminiDir,
                    profileName,
                    DefaultCredStore,
                    DefaultProcessController,
                    onProgress);
            }
        }

        internal static OpResult SwitchProfile(
            string profilesDir,
            string geminiDir,
            string profileName,
            ICredentialStore credStore,
            IProcessController processController,
            Action<string> onProgress)
        {
            OpResult result = new OpResult();
            FileBackup[] backups = null;
            byte[] previousBlob = null;
            bool filesModified = false;
            bool credModified = false;

            try
            {
                if (string.IsNullOrEmpty(profileName))
                    return Fail(result, onProgress, "Geçersiz profil adı.");

                string profilesRoot = Path.GetFullPath(profilesDir)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string sourceDir = Path.GetFullPath(Path.Combine(profilesRoot, profileName));
                if (!sourceDir.StartsWith(profilesRoot + Path.DirectorySeparatorChar,
                                          StringComparison.OrdinalIgnoreCase))
                {
                    return Fail(result, onProgress, "Geçersiz profil adı: " + profileName);
                }
                if (!Directory.Exists(sourceDir))
                    return Fail(result, onProgress, "Profil bulunamadı: " + profileName);

                string targetEmail = GetProfileEmail(profilesDir, profileName);
                string initialActive = GetActiveEmail(geminiDir, credStore);
                Emit(result, onProgress, (initialActive ?? "bilinmiyor") + "  ->  " + targetEmail);

                // Hedefi, hiçbir şey değiştirmeden önce doğrula.
                string blobPath = Path.Combine(sourceDir, "wincred.bin");
                if (!File.Exists(blobPath))
                    return Fail(result, onProgress, "Profilde wincred.bin yok; geçiş yapılmadı.");

                byte[] targetBlob = File.ReadAllBytes(blobPath);
                BlobValidation validation = InspectBlob(targetBlob, targetEmail);
                if (!validation.IsValid)
                    return Fail(result, onProgress, "Profildeki kimlik bilgisi geçersiz: " + validation.Error);

                if (validation.Warning != null)
                {
                    result.Warning = true;
                    Emit(result, onProgress, "Uyarı: " + validation.Warning);
                }

                // IDE yolunu kapatmadan önce tespit et (özel kurulum dizini varsa yakalanır).
                string exePath = processController.FindAntigravityExe();

                // 1. Önce Antigravity'yi nazikçe kapat (yarış durumunu önle).
                string stopError;
                if (!processController.StopAntigravity(
                    delegate(string msg) { Emit(result, onProgress, "[1/5] " + msg); },
                    out stopError))
                {
                    return Fail(result, onProgress,
                                "Antigravity kapatılamadı: " + stopError
                                + ". Hiçbir kimlik bilgisi değiştirilmedi.");
                }
                Emit(result, onProgress, "[1/5] Antigravity süreçleri kapatıldı.");

                // 2. IDE kapandıktan sonra mevcut hesabın en güncel oturumunu sakla.
                string currentEmail = GetActiveEmail(geminiDir, credStore);
                if (string.Equals(currentEmail, targetEmail, StringComparison.OrdinalIgnoreCase))
                {
                    Emit(result, onProgress, "[2/5] Hedef hesap zaten aktifti; mevcut profil üzerine yazılmadı.");
                }
                else
                {
                    SnapshotCurrent(profilesDir, geminiDir, currentEmail, credStore, result, onProgress);
                }

                // 3. Oturum JSON dosyalarını yedekle ve hedefinkilerle atomik değiştir.
                string backupError = BackupSessionFiles(geminiDir, out backups);
                if (backupError != null)
                    return Fail(result, onProgress, "Token dosyaları yedeklenemedi: " + backupError);

                filesModified = true;
                string copyError = CopySessionFiles(sourceDir, geminiDir, result, onProgress);
                if (copyError != null)
                {
                    string rollback = RollbackAll(credStore, null, false, backups, true);
                    filesModified = false;
                    return Fail(result, onProgress, "Token dosyaları güncellenemedi: " + copyError + rollback);
                }

                // 4. Credential Manager: yaz, doğrula, hata halinde geri al.
                previousBlob = credStore.ReadBlob();
                credModified = true;
                string writeError;
                if (!TryWriteCredential(credStore, targetBlob, out writeError))
                {
                    string rollback = RollbackAll(credStore, previousBlob, true, backups, true);
                    credModified = false;
                    filesModified = false;
                    return Fail(result, onProgress,
                                "Credential Manager güncellenemedi: " + writeError + "." + rollback);
                }
                Emit(result, onProgress, "[4/5] Credential Manager (" + credStore.TargetName + ") güncellendi ve doğrulandı.");

                // 5. Antigravity'yi hemen başlat; başarısız olursa kimliği geri al.
                if (string.IsNullOrEmpty(exePath))
                {
                    result.Warning = true;
                    result.Ok = true;
                    Emit(result, onProgress,
                         "[5/5] Uyarı: Antigravity.exe bulunamadı; kimlik güncellendi, IDE'yi elle açabilirsin.");
                    return result;
                }

                string launchError;
                if (!processController.LaunchAntigravity(exePath, out launchError))
                {
                    string rollback = RollbackAll(credStore, previousBlob, true, backups, true);
                    credModified = false;
                    filesModified = false;
                    return Fail(result, onProgress,
                                "Antigravity yeniden başlatılamadı: " + launchError + "." + rollback);
                }

                result.Ok = true;
                Emit(result, onProgress, "[5/5] Antigravity yeni hesapla başlatıldı: " + targetEmail);
                return result;
            }
            catch (Exception ex)
            {
                string rollback = (filesModified || credModified)
                    ? RollbackAll(credStore, previousBlob, credModified, backups, filesModified)
                    : string.Empty;
                return Fail(result, onProgress, "Geçiş sırasında hata: " + ex.Message + rollback);
            }
        }

        private static string RollbackAll(
            ICredentialStore credStore,
            byte[] previousBlob,
            bool credModified,
            FileBackup[] backups,
            bool filesModified)
        {
            StringBuilder sb = new StringBuilder();
            if (credModified)
                sb.Append(RollbackCredential(credStore, previousBlob));
            if (filesModified && !RestoreSessionFiles(backups))
                sb.Append(" Token dosyaları geri yazılamadı!");
            return sb.ToString();
        }

        private static void Emit(OpResult result, Action<string> onProgress, string line)
        {
            result.Log.AppendLine(line);
            if (onProgress != null)
                onProgress(line);
        }

        private static OpResult Fail(OpResult result, Action<string> onProgress, string message)
        {
            result.Ok = false;
            Emit(result, onProgress, message);
            return result;
        }

        private static void SnapshotCurrent(
            string profilesDir,
            string geminiDir,
            string currentEmail,
            ICredentialStore credStore,
            OpResult result,
            Action<string> onProgress)
        {
            if (!IsValidEmail(currentEmail))
            {
                result.Warning = true;
                Emit(result, onProgress, "[2/5] Aktif e-posta okunamadı; snapshot atlandı.");
                return;
            }

            try
            {
                OpResult snapshot = SaveProfile(profilesDir, geminiDir, currentEmail, credStore);
                if (snapshot.Ok)
                {
                    Emit(result, onProgress, "[2/5] " + currentEmail + " profili güncellendi.");
                    if (snapshot.Warning)
                        result.Warning = true;
                }
                else
                {
                    result.Warning = true;
                    Emit(result, onProgress, "[2/5] Uyarı: " + snapshot.Log.ToString().Trim());
                }
            }
            catch (Exception ex)
            {
                result.Warning = true;
                Emit(result, onProgress, "[2/5] Uyarı: mevcut hesap kaydedilemedi: " + ex.Message);
            }
        }

        private static string CopySessionFiles(
            string sourceDir,
            string geminiDir,
            OpResult result,
            Action<string> onProgress)
        {
            try
            {
                foreach (string file in SessionJsonFiles)
                {
                    string source = Path.Combine(sourceDir, file);
                    if (File.Exists(source))
                    {
                        byte[] data = File.ReadAllBytes(source);
                        WriteBytesAtomic(Path.Combine(geminiDir, file), data, false);
                        Emit(result, onProgress, "[3/5] " + file + " güncellendi.");
                    }
                }
                return null;
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }

        internal static BlobValidation InspectBlob(byte[] blob, string expectedEmail)
        {
            BlobValidation validation = new BlobValidation();

            if (blob == null || blob.Length == 0)
            {
                validation.Error = "boş blob";
                return validation;
            }
            if (blob.Length > MaxCredentialBlobSize)
            {
                validation.Error = "blob " + blob.Length + " byte, sınır " + MaxCredentialBlobSize;
                return validation;
            }

            string text = BlobText(blob);
            if (string.IsNullOrEmpty(text))
            {
                validation.Error = "blob geçerli UTF-8 metin değil";
                return validation;
            }

            string trimmed = text.TrimStart('\uFEFF').Trim();
            if (trimmed.Length < 2 || trimmed[0] != '{' || trimmed[trimmed.Length - 1] != '}')
            {
                validation.Error = "blob geçerli JSON nesnesi değil";
                return validation;
            }

            string email;
            bool hasAccess;
            bool hasRefresh;
            ExtractBlobFields(trimmed, out email, out hasAccess, out hasRefresh);

            validation.Email = email;
            if (!string.IsNullOrEmpty(email) &&
                !string.IsNullOrEmpty(expectedEmail) &&
                !string.Equals(email, expectedEmail, StringComparison.OrdinalIgnoreCase))
            {
                validation.Error = "blob e-postası (" + email + ") hedef (" + expectedEmail + ") ile uyuşmuyor";
                return validation;
            }

            validation.HasAccessToken = hasAccess;
            validation.HasRefreshToken = hasRefresh;
            if (!hasAccess && !hasRefresh)
            {
                validation.Error = "token alanları bulunamadı";
                return validation;
            }

            if (!hasRefresh)
                validation.Warning = "refresh_token eksik (oturum kısa sürede düşebilir)";

            return validation;
        }

        internal static string ValidateBlob(byte[] blob, string expectedEmail)
        {
            return InspectBlob(blob, expectedEmail).Error;
        }

        private static bool TryWriteCredential(
            ICredentialStore credStore,
            byte[] blob,
            out string detail)
        {
            detail = null;
            int win32Error;
            if (!credStore.WriteBlob(blob, out win32Error))
            {
                detail = "CredWrite başarısız (Win32 hata " + win32Error + ")";
                return false;
            }
            if (!BlobsEqual(blob, credStore.ReadBlob()))
            {
                detail = "geri okunan blob hedefle eşleşmiyor";
                return false;
            }
            return true;
        }

        private static string RollbackCredential(ICredentialStore credStore, byte[] previousBlob)
        {
            if (previousBlob == null)
                return " Önceki kimlik okunamadı; rollback atlandı.";
            int win32Error;
            bool restored = credStore.WriteBlob(previousBlob, out win32Error)
                            && BlobsEqual(previousBlob, credStore.ReadBlob());
            return restored ? " Önceki kimlik geri yazıldı." : " Önceki kimlik geri yazılamadı!";
        }

        private static string BackupSessionFiles(string geminiDir, out FileBackup[] backups)
        {
            backups = new FileBackup[SessionJsonFiles.Length];
            try
            {
                for (int i = 0; i < SessionJsonFiles.Length; i++)
                {
                    string path = Path.Combine(geminiDir, SessionJsonFiles[i]);
                    backups[i] = new FileBackup();
                    backups[i].Path = path;
                    backups[i].Content = File.Exists(path) ? File.ReadAllBytes(path) : null;
                }
                return null;
            }
            catch (Exception ex)
            {
                backups = null;
                return ex.Message;
            }
        }

        private static bool RestoreSessionFiles(FileBackup[] backups)
        {
            if (backups == null)
                return true;

            bool restored = true;
            foreach (FileBackup backup in backups)
            {
                try
                {
                    if (backup.Content == null)
                    {
                        if (File.Exists(backup.Path))
                            File.Delete(backup.Path);
                    }
                    else
                    {
                        WriteBytesAtomic(backup.Path, backup.Content, false);
                    }
                }
                catch (IOException) { restored = false; }
                catch (UnauthorizedAccessException) { restored = false; }
            }
            return restored;
        }
    }
}
