using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace GravSwitch
{
    internal static class CoreTests
    {
        private static int passed;
        private static int failed;

        private sealed class FakeCredStore : ICredentialStore
        {
            public byte[] StoredBlob;
            public bool FailWrite;
            public bool CorruptReadAfterWrite;
            public readonly List<string> Events;

            public string TargetName
            {
                get { return "gemini:antigravity-unified"; }
            }

            public FakeCredStore(List<string> events)
            {
                Events = events;
            }

            public byte[] ReadBlob()
            {
                if (StoredBlob == null)
                    return null;
                byte[] copy = new byte[StoredBlob.Length];
                Buffer.BlockCopy(StoredBlob, 0, copy, 0, StoredBlob.Length);
                return copy;
            }

            public bool WriteBlob(byte[] blob, out int win32Error)
            {
                win32Error = 0;
                if (Events != null)
                    Events.Add("WriteBlob");

                if (FailWrite)
                {
                    win32Error = 5;
                    return false;
                }

                if (CorruptReadAfterWrite)
                {
                    StoredBlob = Encoding.UTF8.GetBytes("{\"corrupted\":true}");
                    CorruptReadAfterWrite = false; // Sonraki rollback yazımı temiz olsun.
                    return true;
                }

                StoredBlob = new byte[blob.Length];
                Buffer.BlockCopy(blob, 0, StoredBlob, 0, blob.Length);
                return true;
            }
        }

        private sealed class FakeProcessController : IProcessController
        {
            public string ExePath = @"C:\Users\Test\AppData\Local\Programs\Antigravity\Antigravity.exe";
            public bool FailStop;
            public bool FailLaunch;
            public bool ThrowOnLaunch;
            public bool StopCalled;
            public bool LaunchCalled;
            public string LaunchedExePath;
            public readonly List<string> Events;

            public FakeProcessController(List<string> events)
            {
                Events = events;
            }

            public string FindAntigravityExe()
            {
                if (Events != null)
                    Events.Add("FindExe");
                return ExePath;
            }

            public bool StopAntigravity(Action<string> onProgress, out string error)
            {
                StopCalled = true;
                if (Events != null)
                    Events.Add("Stop");
                if (onProgress != null)
                    onProgress("fake stop");
                if (FailStop)
                {
                    error = "process locked";
                    return false;
                }
                error = null;
                return true;
            }

            public bool LaunchAntigravity(string exePath, out string error)
            {
                LaunchCalled = true;
                LaunchedExePath = exePath;
                if (Events != null)
                    Events.Add("Launch");
                if (ThrowOnLaunch)
                    throw new InvalidOperationException("unexpected launch boom");
                if (FailLaunch)
                {
                    error = "launch crashed";
                    return false;
                }
                error = null;
                return true;
            }
        }

        private static void Check(string name, bool condition)
        {
            if (condition)
            {
                passed++;
                Console.WriteLine("PASS  " + name);
            }
            else
            {
                failed++;
                Console.WriteLine("FAIL  " + name);
            }
        }

        private static bool BytesEqual(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length)
                return false;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i])
                    return false;
            }
            return true;
        }

        private static byte[] MakeBlob(string email, string accessToken, string refreshToken)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("{\"id_token_email\":\"").Append(email).Append("\",\"token\":{");
            bool first = true;
            if (accessToken != null)
            {
                sb.Append("\"access_token\":\"").Append(accessToken).Append("\"");
                first = false;
            }
            if (refreshToken != null)
            {
                if (!first) sb.Append(",");
                sb.Append("\"refresh_token\":\"").Append(refreshToken).Append("\"");
            }
            sb.Append("}}");
            return Encoding.UTF8.GetBytes(sb.ToString());
        }

        private static void SetupSwitchEnv(
            string root,
            out string profilesDir,
            out string geminiDir,
            out byte[] activeBlob,
            out byte[] targetBlob)
        {
            Directory.CreateDirectory(root);
            profilesDir = Path.Combine(root, "auth_profiles");
            geminiDir = Path.Combine(root, ".gemini");
            Directory.CreateDirectory(profilesDir);
            Directory.CreateDirectory(geminiDir);

            activeBlob = MakeBlob("active@example.com", "act_access_new", "act_refresh_new");
            targetBlob = MakeBlob("target@example.com", "tgt_access", "tgt_refresh");

            string activeDir = Path.Combine(profilesDir, "active_at_example_com");
            Directory.CreateDirectory(activeDir);
            File.WriteAllBytes(Path.Combine(activeDir, "wincred.bin"),
                               MakeBlob("active@example.com", "act_access_old", "act_refresh_old"));
            File.WriteAllText(Path.Combine(activeDir, "profile.json"),
                              "{\"email\":\"active@example.com\"}");

            string targetDir = Path.Combine(profilesDir, "target_at_example_com");
            Directory.CreateDirectory(targetDir);
            File.WriteAllBytes(Path.Combine(targetDir, "wincred.bin"), targetBlob);
            File.WriteAllText(Path.Combine(targetDir, "profile.json"),
                              "{\"email\":\"target@example.com\"}");
            File.WriteAllText(Path.Combine(targetDir, "google_accounts.json"),
                              "{\"active\":\"target@example.com\"}");
            File.WriteAllText(Path.Combine(targetDir, "oauth_creds.json"),
                              "{\"access_token\":\"tgt_legacy\"}");

            File.WriteAllText(Path.Combine(geminiDir, "google_accounts.json"),
                              "{\"active\":\"active@example.com\"}");
            File.WriteAllText(Path.Combine(geminiDir, "oauth_creds.json"),
                              "{\"access_token\":\"act_legacy\"}");
        }

        private static void Main()
        {
            string temp = Path.Combine(Path.GetTempPath(),
                                       "gravswitch_tests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temp);
            try
            {
                // ── E-posta doğrulama ───────────────────────────────────────
                Check("valid email", AccountSwitcher.IsValidEmail("a.b@c.com"));
                Check("valid multi-label email", AccountSwitcher.IsValidEmail("a@sub.example.co.uk"));
                Check("invalid email without dot", !AccountSwitcher.IsValidEmail("a@b"));
                Check("invalid empty email", !AccountSwitcher.IsValidEmail(""));
                Check("control char email rejected", !AccountSwitcher.IsValidEmail("a\u0001@b.com"));
                Check("whitespace email rejected", !AccountSwitcher.IsValidEmail("a b@c.com"));
                Check("multiple @ email rejected", !AccountSwitcher.IsValidEmail("a@b@c.com"));
                Check("leading dot domain rejected", !AccountSwitcher.IsValidEmail("a@.com"));
                Check("trailing dot email rejected", !AccountSwitcher.IsValidEmail("a@b."));

                // ── Profil adı kodlaması ────────────────────────────────────
                Check("safe name", AccountSwitcher.SafeName("a.b@c.com") == "a_b_at_c_com");
                string traversal = AccountSwitcher.SafeName("..\\..\\x@y.com");
                Check("safe name strips separators",
                      traversal.IndexOf('\\') < 0 && traversal.IndexOf('/') < 0);

                // ── Metadata > JSON > klasör adı ────────────────────────────
                string profilesRoot = Path.Combine(temp, "profiles_basic");
                Directory.CreateDirectory(profilesRoot);

                string metaDir = Path.Combine(profilesRoot, "a_b_at_c_com");
                Directory.CreateDirectory(metaDir);
                File.WriteAllText(Path.Combine(metaDir, "profile.json"),
                                  "{\"email\":\"meta@example.com\"}");
                File.WriteAllText(Path.Combine(metaDir, "google_accounts.json"),
                                  "{\"active\":\"json@example.com\"}");
                Check("metadata wins",
                      AccountSwitcher.GetProfileEmail(profilesRoot, "a_b_at_c_com") == "meta@example.com");

                string jsonDir = Path.Combine(profilesRoot, "x_y_at_z_com");
                Directory.CreateDirectory(jsonDir);
                File.WriteAllText(Path.Combine(jsonDir, "google_accounts.json"),
                                  "{\"active\":\"x.y@z.com\"}");
                Check("json wins over folder heuristic",
                      AccountSwitcher.GetProfileEmail(profilesRoot, "x_y_at_z_com") == "x.y@z.com");

                string heuristicDir = Path.Combine(profilesRoot, "q_r_at_s_com");
                Directory.CreateDirectory(heuristicDir);
                Check("folder heuristic fallback",
                      AccountSwitcher.GetProfileEmail(profilesRoot, "q_r_at_s_com") == "q_r@s.com");

                // ── Çakışan klasör adları hash alır ─────────────────────────
                string hashed = AccountSwitcher.ProfileFolderName(profilesRoot, "a_b@c.com");
                Check("collision gets hash",
                      hashed.StartsWith("a_b_at_c_com_", StringComparison.Ordinal)
                      && hashed.Length > "a_b_at_c_com_".Length);
                string selfDir = Path.Combine(profilesRoot, "meta_at_example_com");
                Directory.CreateDirectory(selfDir);
                File.WriteAllText(Path.Combine(selfDir, "profile.json"),
                                  "{\"email\":\"meta@example.com\"}");
                Check("same email keeps folder",
                      AccountSwitcher.ProfileFolderName(profilesRoot, "meta@example.com") == "meta_at_example_com");

                // ── JSON tarayıcı uç durumları ──────────────────────────────
                string trickyJson = "{\"note\":\"\\\"id_token_email\\\":\\\"fake@x.com\\\"\","
                                    + "\"nested\":{\"key\":\"a\\\\b\\\"c\"},"
                                    + "\"id_token_email\":\"user\\u0040example.com\"}";
                Check("json unescapes backslash and quote",
                      AccountSwitcher.JsonString(trickyJson, "key") == "a\\b\"c");
                Check("json decodes unicode and ignores quoted fake key",
                      AccountSwitcher.JsonString(trickyJson, "id_token_email") == "user@example.com");
                Check("json missing key returns null",
                      AccountSwitcher.JsonString(trickyJson, "nonexistent") == null);

                // ── Sıkı UTF-8 ve Blob doğrulama / sağlık ───────────────────
                byte[] badUtf8 = new byte[] { 0xFF, 0xFE, 0x80, 0x7B, 0x7D };
                Check("invalid utf8 blob rejected",
                      AccountSwitcher.ValidateBlob(badUtf8, "a@b.com") != null);

                byte[] good = MakeBlob("a@b.com", "x", "y");
                BlobValidation goodVal = AccountSwitcher.InspectBlob(good, "a@b.com");
                Check("valid blob with refresh has no warning",
                      goodVal.IsValid && goodVal.Warning == null && goodVal.HasRefreshToken);
                Check("wrong account rejected", AccountSwitcher.ValidateBlob(good, "c@d.com") != null);

                byte[] accessOnly = MakeBlob("a@b.com", "x", null);
                BlobValidation warnVal = AccountSwitcher.InspectBlob(accessOnly, "a@b.com");
                Check("access-only blob valid with warning",
                      warnVal.IsValid && warnVal.Warning != null && !warnVal.HasRefreshToken);

                byte[] noTokens = Encoding.UTF8.GetBytes("{\"id_token_email\":\"a@b.com\"}");
                Check("blob without tokens rejected",
                      AccountSwitcher.ValidateBlob(noTokens, "a@b.com") != null);
                Check("empty blob rejected", AccountSwitcher.ValidateBlob(new byte[0], "a@b.com") != null);

                byte[] emptyStringTokens = MakeBlob("a@b.com", "", "");
                Check("empty string tokens rejected",
                      AccountSwitcher.ValidateBlob(emptyStringTokens, "a@b.com") != null);

                byte[] emptyRefreshWithAccess = MakeBlob("a@b.com", "x", "");
                BlobValidation emptyRefVal = AccountSwitcher.InspectBlob(emptyRefreshWithAccess, "a@b.com");
                Check("empty refresh_token warns when access_token present",
                      emptyRefVal.IsValid && emptyRefVal.Warning != null && !emptyRefVal.HasRefreshToken);

                byte[] truncatedJson = Encoding.UTF8.GetBytes("{\"id_token_email\":\"a@b.com\",\"refresh_token\":\"r\"");
                Check("truncated non-object json rejected",
                      AccountSwitcher.ValidateBlob(truncatedJson, "a@b.com") != null);

                byte[] bomPrefix = new byte[] { 0xEF, 0xBB, 0xBF };
                byte[] bomBlob = new byte[bomPrefix.Length + good.Length];
                Buffer.BlockCopy(bomPrefix, 0, bomBlob, 0, bomPrefix.Length);
                Buffer.BlockCopy(good, 0, bomBlob, bomPrefix.Length, good.Length);
                BlobValidation bomVal = AccountSwitcher.InspectBlob(bomBlob, "a@b.com");
                Check("utf8 bom prefixed blob accepted",
                      bomVal.IsValid && bomVal.HasRefreshToken);

                string bigToken = new string('a', 2600);
                byte[] oversize = MakeBlob("a@b.com", bigToken, "r");
                Check("oversize blob rejected", AccountSwitcher.ValidateBlob(oversize, "a@b.com") != null);

                // ── ListProfiles alt çizgi davranışı ────────────────────────
                string listDir = Path.Combine(temp, "list_test");
                Directory.CreateDirectory(Path.Combine(listDir, "_temp"));
                string underscoreProfile = Path.Combine(listDir, "_user_at_example_com");
                Directory.CreateDirectory(underscoreProfile);
                File.WriteAllText(Path.Combine(underscoreProfile, "profile.json"),
                                  "{\"email\":\"_user@example.com\"}");
                string[] listed = AccountSwitcher.ListProfiles(listDir);
                Check("ListProfiles keeps underscore email with metadata",
                      listed.Length == 1 && listed[0] == "_user_at_example_com");

                // ── Atomik yazım ve .bak yedeği ─────────────────────────────
                string atomicDir = Path.Combine(temp, "atomic");
                Directory.CreateDirectory(atomicDir);
                string atomicFile = Path.Combine(atomicDir, "wincred.bin");
                byte[] firstBytes = Encoding.UTF8.GetBytes("first-payload");
                byte[] secondBytes = Encoding.UTF8.GetBytes("second-payload");

                AccountSwitcher.WriteBytesAtomic(atomicFile, firstBytes, true);
                Check("atomic create writes file",
                      BytesEqual(File.ReadAllBytes(atomicFile), firstBytes));
                Check("atomic create has no backup yet",
                      !File.Exists(atomicFile + ".bak"));

                AccountSwitcher.WriteBytesAtomic(atomicFile, secondBytes, true);
                Check("atomic overwrite updates file",
                      BytesEqual(File.ReadAllBytes(atomicFile), secondBytes));
                Check("atomic overwrite preserves .bak",
                      File.Exists(atomicFile + ".bak")
                      && BytesEqual(File.ReadAllBytes(atomicFile + ".bak"), firstBytes));

                AccountSwitcher.WriteBytesAtomic(atomicFile, secondBytes, true);
                Check("atomic identical rewrite preserves distinct .bak",
                      File.Exists(atomicFile + ".bak")
                      && BytesEqual(File.ReadAllBytes(atomicFile + ".bak"), firstBytes));

                Check("atomic write leaves no .tmp files",
                      Directory.GetFiles(atomicDir, "*.tmp").Length == 0);

                // ── InspectProfile metadata & sağlık okuma ──────────────────
                {
                    string inspectRoot = Path.Combine(temp, "inspect_test");
                    string pDir = Path.Combine(inspectRoot, "ins_at_example_com");
                    Directory.CreateDirectory(pDir);
                    File.WriteAllText(Path.Combine(pDir, "profile.json"),
                                      "{\"email\":\"ins@example.com\",\"saved_at\":\"2026-12-13T10:15:30Z\"}");
                    File.WriteAllBytes(Path.Combine(pDir, "wincred.bin"),
                                       MakeBlob("ins@example.com", "acc", "ref"));
                    ProfileInfo pi = AccountSwitcher.InspectProfile(inspectRoot, "ins_at_example_com");
                    Check("InspectProfile reads email and Ready health",
                          pi.Email == "ins@example.com" && pi.Health == ProfileHealth.Ready);
                    Check("InspectProfile parses saved_at utc",
                          pi.SavedAtUtc.HasValue
                          && pi.SavedAtUtc.Value == new DateTime(2026, 12, 13, 10, 15, 30, DateTimeKind.Utc));
                }

                // ── Süreç eşleştirme ────────────────────────────────────────
                Check("matches Antigravity",
                      WinProcessController.IsTargetProcess("Antigravity", null));
                Check("matches language_server in Antigravity",
                      WinProcessController.IsTargetProcess(
                          "language_server",
                          @"C:\Users\X\AppData\Local\Programs\Antigravity\resources\language_server.exe"));
                Check("matches language_server_windows_x64 in Antigravity",
                      WinProcessController.IsTargetProcess(
                          "language_server_windows_x64",
                          @"C:\Program Files\Antigravity\bin\language_server_windows_x64.exe"));
                Check("rejects language_server outside Antigravity",
                      !WinProcessController.IsTargetProcess(
                          "language_server",
                          @"C:\Tools\OtherIde\language_server.exe"));
                Check("rejects unrelated process",
                      !WinProcessController.IsTargetProcess("notepad", @"C:\Windows\notepad.exe"));

                // ── WinCredStore hedef seçimi & unified şema ────────────────
                {
                    List<CredCandidate> empty = new List<CredCandidate>();
                    Check("SelectBestTarget empty defaults to unified",
                          WinCredStore.SelectBestTarget(empty) == WinCredStore.UnifiedTarget);

                    List<CredCandidate> legacyOnly = new List<CredCandidate>();
                    CredCandidate leg = new CredCandidate();
                    leg.TargetName = WinCredStore.LegacyTarget;
                    leg.LastWrittenTicks = 100;
                    legacyOnly.Add(leg);
                    Check("SelectBestTarget picks legacy when only legacy present",
                          WinCredStore.SelectBestTarget(legacyOnly) == WinCredStore.LegacyTarget);

                    List<CredCandidate> unifiedNewer = new List<CredCandidate>();
                    CredCandidate uni = new CredCandidate();
                    uni.TargetName = WinCredStore.UnifiedTarget;
                    uni.LastWrittenTicks = 200;
                    unifiedNewer.Add(leg);
                    unifiedNewer.Add(uni);
                    Check("SelectBestTarget picks newer unified over legacy",
                          WinCredStore.SelectBestTarget(unifiedNewer) == WinCredStore.UnifiedTarget);

                    List<CredCandidate> tie = new List<CredCandidate>();
                    CredCandidate uniTie = new CredCandidate();
                    uniTie.TargetName = WinCredStore.UnifiedTarget;
                    uniTie.LastWrittenTicks = 100;
                    tie.Add(leg);
                    tie.Add(uniTie);
                    Check("SelectBestTarget prefers unified on tie",
                          WinCredStore.SelectBestTarget(tie) == WinCredStore.UnifiedTarget);

                    List<CredCandidate> futureAndUnrelated = new List<CredCandidate>();
                    CredCandidate unrelated = new CredCandidate();
                    unrelated.TargetName = "git:https://github.com";
                    unrelated.LastWrittenTicks = 9999;
                    CredCandidate future = new CredCandidate();
                    future.TargetName = "gemini:antigravity-v3";
                    future.LastWrittenTicks = 500;
                    futureAndUnrelated.Add(unrelated);
                    futureAndUnrelated.Add(uniTie);
                    futureAndUnrelated.Add(future);
                    Check("SelectBestTarget picks newest matching and ignores unrelated",
                          WinCredStore.SelectBestTarget(futureAndUnrelated) == "gemini:antigravity-v3");

                    Check("DefaultUserNameForTarget unified",
                          WinCredStore.DefaultUserNameForTarget("gemini:antigravity-unified") == "antigravity-unified");
                    Check("DefaultUserNameForTarget legacy",
                          WinCredStore.DefaultUserNameForTarget("gemini:antigravity") == "antigravity");

                    byte[] unifiedPayload = Encoding.UTF8.GetBytes(
                        "{\"token\":{\"access_token\":\"acc\",\"token_type\":\"Bearer\","
                        + "\"refresh_token\":\"ref\",\"expiry\":\"2026-12-13T16:00:00Z\"},"
                        + "\"auth_method\":\"oauth-personal\",\"unified\":true,"
                        + "\"id_token_email\":\"new@example.com\",\"writer_id\":\"123\"}");
                    BlobValidation unifiedVal = AccountSwitcher.InspectBlob(unifiedPayload, "new@example.com");
                    Check("InspectBlob accepts unified payload schema",
                          unifiedVal.IsValid && unifiedVal.HasRefreshToken && unifiedVal.Email == "new@example.com");
                }

                // ── SwitchProfile durum makinesi: Happy path ────────────────
                {
                    string caseDir = Path.Combine(temp, "sw_happy");
                    string pDir, gDir;
                    byte[] aBlob, tBlob;
                    SetupSwitchEnv(caseDir, out pDir, out gDir, out aBlob, out tBlob);

                    List<string> events = new List<string>();
                    FakeCredStore cred = new FakeCredStore(events);
                    cred.StoredBlob = aBlob;
                    FakeProcessController proc = new FakeProcessController(events);

                    OpResult res = AccountSwitcher.SwitchProfile(
                        pDir, gDir, "target_at_example_com", cred, proc, null);

                    int stopIdx = events.IndexOf("Stop");
                    int writeIdx = events.IndexOf("WriteBlob");
                    int launchIdx = events.IndexOf("Launch");
                    string activeWincred = Path.Combine(pDir, "active_at_example_com", "wincred.bin");

                    Check("switch happy path ok", res.Ok && !res.Warning);
                    Check("switch stops before writing blob",
                          stopIdx >= 0 && writeIdx > stopIdx && launchIdx > writeIdx);
                    Check("switch writes target blob", BytesEqual(cred.StoredBlob, tBlob));
                    Check("switch snapshots previous account with .bak",
                          BytesEqual(File.ReadAllBytes(activeWincred), aBlob)
                          && File.Exists(activeWincred + ".bak"));
                    Check("switch copies session json files",
                          File.ReadAllText(Path.Combine(gDir, "google_accounts.json"))
                              .Contains("target@example.com"));
                    Check("switch launches IDE", proc.LaunchCalled);
                }

                // ── SwitchProfile: Stop başarısız ───────────────────────────
                {
                    string caseDir = Path.Combine(temp, "sw_stop_fail");
                    string pDir, gDir;
                    byte[] aBlob, tBlob;
                    SetupSwitchEnv(caseDir, out pDir, out gDir, out aBlob, out tBlob);

                    List<string> events = new List<string>();
                    FakeCredStore cred = new FakeCredStore(events);
                    cred.StoredBlob = aBlob;
                    FakeProcessController proc = new FakeProcessController(events);
                    proc.FailStop = true;

                    OpResult res = AccountSwitcher.SwitchProfile(
                        pDir, gDir, "target_at_example_com", cred, proc, null);

                    Check("stop fail returns !Ok", !res.Ok);
                    Check("stop fail leaves credential untouched",
                          BytesEqual(cred.StoredBlob, aBlob));
                    Check("stop fail leaves session files untouched",
                          File.ReadAllText(Path.Combine(gDir, "google_accounts.json"))
                              .Contains("active@example.com"));
                    Check("stop fail does not launch", !proc.LaunchCalled);
                }

                // ── SwitchProfile: Write başarısız -> rollback ──────────────
                {
                    string caseDir = Path.Combine(temp, "sw_write_fail");
                    string pDir, gDir;
                    byte[] aBlob, tBlob;
                    SetupSwitchEnv(caseDir, out pDir, out gDir, out aBlob, out tBlob);

                    FakeCredStore cred = new FakeCredStore(null);
                    cred.StoredBlob = aBlob;
                    cred.FailWrite = true;
                    FakeProcessController proc = new FakeProcessController(null);

                    OpResult res = AccountSwitcher.SwitchProfile(
                        pDir, gDir, "target_at_example_com", cred, proc, null);

                    Check("write fail returns !Ok", !res.Ok);
                    Check("write fail preserves previous cred",
                          BytesEqual(cred.StoredBlob, aBlob));
                    Check("write fail restores session files",
                          File.ReadAllText(Path.Combine(gDir, "google_accounts.json"))
                              .Contains("active@example.com"));
                    Check("write fail does not launch", !proc.LaunchCalled);
                }

                // ── SwitchProfile: Read-back uyumsuzluğu -> rollback ────────
                {
                    string caseDir = Path.Combine(temp, "sw_verify_fail");
                    string pDir, gDir;
                    byte[] aBlob, tBlob;
                    SetupSwitchEnv(caseDir, out pDir, out gDir, out aBlob, out tBlob);

                    FakeCredStore cred = new FakeCredStore(null);
                    cred.StoredBlob = aBlob;
                    cred.CorruptReadAfterWrite = true;
                    FakeProcessController proc = new FakeProcessController(null);

                    OpResult res = AccountSwitcher.SwitchProfile(
                        pDir, gDir, "target_at_example_com", cred, proc, null);

                    Check("verify fail returns !Ok", !res.Ok);
                    Check("verify fail rolls back cred",
                          BytesEqual(cred.StoredBlob, aBlob));
                    Check("verify fail restores session files",
                          File.ReadAllText(Path.Combine(gDir, "oauth_creds.json"))
                              .Contains("act_legacy"));
                    Check("verify fail does not launch", !proc.LaunchCalled);
                }

                // ── SwitchProfile: Launch başarısız -> tam rollback ─────────
                {
                    string caseDir = Path.Combine(temp, "sw_launch_fail");
                    string pDir, gDir;
                    byte[] aBlob, tBlob;
                    SetupSwitchEnv(caseDir, out pDir, out gDir, out aBlob, out tBlob);

                    FakeCredStore cred = new FakeCredStore(null);
                    cred.StoredBlob = aBlob;
                    FakeProcessController proc = new FakeProcessController(null);
                    proc.FailLaunch = true;

                    OpResult res = AccountSwitcher.SwitchProfile(
                        pDir, gDir, "target_at_example_com", cred, proc, null);

                    Check("launch fail returns !Ok", !res.Ok);
                    Check("launch fail rolls back cred",
                          BytesEqual(cred.StoredBlob, aBlob));
                    Check("launch fail restores session files",
                          File.ReadAllText(Path.Combine(gDir, "google_accounts.json"))
                              .Contains("active@example.com"));
                }

                // ── SwitchProfile: Exe yolu yok -> uyarıyla başarılı ────────
                {
                    string caseDir = Path.Combine(temp, "sw_no_exe");
                    string pDir, gDir;
                    byte[] aBlob, tBlob;
                    SetupSwitchEnv(caseDir, out pDir, out gDir, out aBlob, out tBlob);

                    FakeCredStore cred = new FakeCredStore(null);
                    cred.StoredBlob = aBlob;
                    FakeProcessController proc = new FakeProcessController(null);
                    proc.ExePath = null;

                    OpResult res = AccountSwitcher.SwitchProfile(
                        pDir, gDir, "target_at_example_com", cred, proc, null);

                    Check("missing exe succeeds with warning",
                          res.Ok && res.Warning && !proc.LaunchCalled);
                    Check("missing exe still switches cred",
                          BytesEqual(cred.StoredBlob, tBlob));
                }

                // ── SwitchProfile: Zaten aktif olan hesaba geçiş ────────────
                {
                    string caseDir = Path.Combine(temp, "sw_same_active");
                    string pDir, gDir;
                    byte[] aBlob, tBlob;
                    SetupSwitchEnv(caseDir, out pDir, out gDir, out aBlob, out tBlob);

                    FakeCredStore cred = new FakeCredStore(null);
                    cred.StoredBlob = tBlob;
                    FakeProcessController proc = new FakeProcessController(null);

                    OpResult res = AccountSwitcher.SwitchProfile(
                        pDir, gDir, "target_at_example_com", cred, proc, null);

                    Check("same active switch succeeds", res.Ok && proc.LaunchCalled);
                    Check("same active switch skips overwriting target snapshot",
                          !File.Exists(Path.Combine(pDir, "target_at_example_com", "wincred.bin.bak")));
                }

                // ── SwitchProfile: Sondaki ters eğik çizgi ile profilesDir ──
                {
                    string caseDir = Path.Combine(temp, "sw_trailing_slash");
                    string pDir, gDir;
                    byte[] aBlob, tBlob;
                    SetupSwitchEnv(caseDir, out pDir, out gDir, out aBlob, out tBlob);

                    FakeCredStore cred = new FakeCredStore(null);
                    cred.StoredBlob = aBlob;
                    FakeProcessController proc = new FakeProcessController(null);

                    OpResult res = AccountSwitcher.SwitchProfile(
                        pDir + Path.DirectorySeparatorChar,
                        gDir,
                        "target_at_example_com",
                        cred,
                        proc,
                        null);

                    Check("trailing separator on profilesDir succeeds",
                          res.Ok && BytesEqual(cred.StoredBlob, tBlob));
                }

                // ── SwitchProfile: Launch beklenmedik istisnası -> tam rollback ─
                {
                    string caseDir = Path.Combine(temp, "sw_launch_throw");
                    string pDir, gDir;
                    byte[] aBlob, tBlob;
                    SetupSwitchEnv(caseDir, out pDir, out gDir, out aBlob, out tBlob);

                    FakeCredStore cred = new FakeCredStore(null);
                    cred.StoredBlob = aBlob;
                    FakeProcessController proc = new FakeProcessController(null);
                    proc.ThrowOnLaunch = true;

                    OpResult res = AccountSwitcher.SwitchProfile(
                        pDir, gDir, "target_at_example_com", cred, proc, null);

                    Check("launch exception returns !Ok", !res.Ok);
                    Check("launch exception rolls back cred",
                          BytesEqual(cred.StoredBlob, aBlob));
                    Check("launch exception restores session files",
                          File.ReadAllText(Path.Combine(gDir, "google_accounts.json"))
                              .Contains("active@example.com"));
                }
            }
            finally
            {
                try { Directory.Delete(temp, true); }
                catch (Exception) { }
            }

            Console.WriteLine(passed + " passed, " + failed + " failed");
            Environment.Exit(failed == 0 ? 0 : 1);
        }
    }
}
