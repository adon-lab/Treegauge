using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TreeGaugeCore;
using Xunit;

namespace TreeGauge.Core.Tests
{
    public class CoreEnginesTests
    {
        private static FolderNode CreateSampleTree()
        {
            var root = new FolderNode { Name = "Root", FullPath = @"C:\Sample" };
            var subOld = new FolderNode { Name = "Archives", FullPath = @"C:\Sample\Archives", Parent = root };
            var subEmpty = new FolderNode { Name = "EmptyDir", FullPath = @"C:\Sample\EmptyDir", Parent = root };

            subOld.DirectFiles.Add(new FileItem
            {
                Name = "video.mp4",
                FullPath = @"C:\Sample\Archives\video.mp4",
                Extension = StringPool.InternExtension(".mp4"),
                RawSize = 500_000_000,
                AllocatedSize = 500_000_000,
                LastWriteTime = DateTime.Now.AddYears(-4),
                LastAccessTime = DateTime.Now.AddYears(-4)
            });
            subOld.DirectFiles.Add(new FileItem
            {
                Name = "zero.tmp",
                FullPath = @"C:\Sample\Archives\zero.tmp",
                Extension = StringPool.InternExtension(".tmp"),
                RawSize = 0,
                AllocatedSize = 0,
                LastWriteTime = DateTime.Now.AddMonths(-8),
                LastAccessTime = DateTime.Now.AddMonths(-8)
            });
            root.DirectFiles.Add(new FileItem
            {
                Name = "report.docx",
                FullPath = @"C:\Sample\report.docx",
                Extension = StringPool.InternExtension(".docx"),
                RawSize = 2_000_000,
                AllocatedSize = 2_000_000,
                LastWriteTime = DateTime.Now.AddDays(-10),
                LastAccessTime = DateTime.Now.AddDays(-2)
            });

            root.SubFolders.Add(subOld);
            root.SubFolders.Add(subEmpty);
            root.FinalizeTree();
            return root;
        }

        [Fact]
        public void StringPool_DeduplicatesExtensionsAndOwners()
        {
            string e1 = StringPool.InternExtension(".PDF");
            string e2 = StringPool.InternExtension(".pdf");
            Assert.Equal(".pdf", e1);
            Assert.True(object.ReferenceEquals(e1, e2));

            string o1 = StringPool.InternOwner(@"CORP\Alice");
            string o2 = StringPool.InternOwner(@"CORP\Alice");
            Assert.True(object.ReferenceEquals(o1, o2));
        }

        [Fact]
        public void Top100Engine_PriorityQueue_ReturnsDescendingOrder()
        {
            var root = CreateSampleTree();
            var top = Top100Engine.BuildTopFiles(root, 2);

            Assert.Equal(2, top.Count);
            Assert.Equal("video.mp4", top[0].Name);
            Assert.Equal(1, top[0].Rank);
            Assert.Equal("report.docx", top[1].Name);
            Assert.Equal(2, top[1].Rank);
        }

        [Fact]
        public void CostEngine_MonthlyProfile_ComputesColdBytesAccurately()
        {
            var root = CreateSampleTree();
            var profile = CostEngine.BuildMonthlyProfile(root, false);

            Assert.Equal(502_000_000L, profile.TotalBytes);
            Assert.Equal(500_000_000L, profile.ColdBytesByMonth[24]); // > 2 ans
            Assert.Equal(0L, profile.ColdBytesByMonth[60]);           // > 5 ans
        }

        [Fact]
        public void AnomaliesEngine_DetectsEmptyFolderZeroFileAndTemp()
        {
            var root = CreateSampleTree();
            var res = AnomaliesEngine.BuildAnomalies(root);

            Assert.True(res.EmptyFolderCount >= 1);
            Assert.True(res.EmptyFileCount >= 1);
            Assert.True(res.TempFileCount >= 1);
        }

        [Fact]
        public async Task Scanner_And_DuplicateEngine_WorkOnRealTempDirectory()
        {
            string dir = Path.Combine(Path.GetTempPath(), "treegauge_net8_test_" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(dir);
            try
            {
                byte[] payload = Enumerable.Repeat((byte)0x5A, 16384).ToArray();
                File.WriteAllBytes(Path.Combine(dir, "dup_a.bin"), payload);
                File.WriteAllBytes(Path.Combine(dir, "dup_b.bin"), payload);
                File.WriteAllText(Path.Combine(dir, "unique.txt"), "TreeGauge .NET 8");

                var scanner = new Scanner();
                var scanRes = await scanner.StartScanAsync(dir, CancellationToken.None);
                Assert.NotNull(scanRes?.Root);
                scanRes.Root.FinalizeTree();
                Assert.Equal(3, scanRes.TotalFiles);

                var dups = DuplicateEngine.FindDuplicates(new[] { dir }, useSha256Content: true);
                Assert.Single(dups);
                Assert.Equal(2, dups[0].Entries.Count);
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        [Fact]
        public void JsonCompat_And_JsonIntegrityHelper_ProtectAgainstTampering()
        {
            string tmpFile = Path.Combine(Path.GetTempPath(), "treegauge_hmac_" + Guid.NewGuid().ToString("N")[..8] + ".json");
            try
            {
                var ser = SafeJsonFactory.CreateSerializer();
                var prefs = new UserPreferences { ThemeMode = "Dark", AuditAutoRotateMb = 10 };
                string json = ser.Serialize(prefs);
                JsonIntegrityHelper.WriteProtectedJson(tmpFile, json);

                string loaded = JsonIntegrityHelper.ReadProtectedJson(tmpFile, out bool tampered);
                Assert.False(tampered);
                var roundTrip = ser.Deserialize<UserPreferences>(loaded);
                Assert.Equal("Dark", roundTrip.ThemeMode);
                Assert.Equal(10, roundTrip.AuditAutoRotateMb);

                // Altération d'un caractère -> rejet strict
                File.WriteAllText(tmpFile, File.ReadAllText(tmpFile).Replace("Dark", "Xark"));
                JsonIntegrityHelper.ReadProtectedJson(tmpFile, out bool tamperedAfter);
                Assert.True(tamperedAfter);
            }
            finally
            {
                try { File.Delete(tmpFile); } catch { }
            }
        }

        [Fact]
        public void JsonCompat_DeserializesI18nBundleChangelogAsArrayList()
        {
            string bundlePath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "TreeGauge.Wpf", "Resources", "I18nBundle.json"));
            Assert.True(File.Exists(bundlePath), "I18nBundle.json introuvable : " + bundlePath);

            var ser = SafeJsonFactory.CreateSerializer();
            var bundle = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(bundlePath));
            Assert.NotNull(bundle);

            var frList = bundle["ChangelogFr"] as System.Collections.ArrayList;
            var enList = bundle["ChangelogEn"] as System.Collections.ArrayList;
            Assert.NotNull(frList);
            Assert.NotNull(enList);
            Assert.True(frList.Count >= 1, "ChangelogFr devrait contenir au moins 1 version.");
            Assert.True(enList.Count >= 1, "ChangelogEn devrait contenir au moins 1 version.");

            var first = frList[0] as Dictionary<string, object>;
            Assert.NotNull(first);
            Assert.Equal("1.0.0", Convert.ToString(first["Tag"]));
            var items = first["Items"] as System.Collections.ArrayList;
            Assert.NotNull(items);
            Assert.True(items.Count >= 2);
        }

        [Fact]
        public void Security_ExecutableIntegrityVerifier_StreamingVerifiesSealedSlotAcrossChunkBoundaryAndCompanionSha()
        {
            string tmpDir = Path.Combine(Path.GetTempPath(), "treegauge_sig_test_" + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(tmpDir);
            string fakeExe = Path.Combine(tmpDir, "FakeTreeGauge.exe");
            string fakeSha = fakeExe + ".sha256";
            try
            {
                // Place le slot scellé volontairement à cheval sur la frontière de chunk 256 Ko (262144) !
                byte[] head = Enumerable.Repeat((byte)0x41, 262100).ToArray();
                byte[] slot = System.Text.Encoding.Unicode.GetBytes("TG_SELF_SHA256_SLOT_V1|" + new string('0', 64) + "|END");
                byte[] tail = Enumerable.Repeat((byte)0x42, 4096).ToArray();

                byte[] unsealed = new byte[head.Length + slot.Length + tail.Length];
                Buffer.BlockCopy(head, 0, unsealed, 0, head.Length);
                Buffer.BlockCopy(slot, 0, unsealed, head.Length, slot.Length);
                Buffer.BlockCopy(tail, 0, unsealed, head.Length + slot.Length, tail.Length);

                string expectedSelf = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(unsealed)).ToLowerInvariant();
                byte[] sealedPatch = System.Text.Encoding.Unicode.GetBytes(expectedSelf);
                int prefixByteLen = System.Text.Encoding.Unicode.GetBytes("TG_SELF_SHA256_SLOT_V1|").Length;
                Buffer.BlockCopy(sealedPatch, 0, unsealed, head.Length + prefixByteLen, sealedPatch.Length);

                File.WriteAllBytes(fakeExe, unsealed);
                string extHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(unsealed)).ToLowerInvariant();
                File.WriteAllText(fakeSha, extHash + "  FakeTreeGauge.exe\r\n");

                // 1. Binaire scellé valide + .sha256 valide -> PASS
                bool ok = ExecutableIntegrityVerifier.VerifyExecutable(fakeExe, false, out string exp, out string comp, out string ext, out string err);
                Assert.True(ok, err);
                Assert.Equal(expectedSelf, exp);
                Assert.Equal(expectedSelf, comp);
                Assert.Equal(extHash, ext);

                // 2. Altération d'1 octet dans la queue -> REJET strict (d'abord sur .sha256 puis sur le slot interne)
                unsealed[unsealed.Length - 1] ^= 0x01;
                File.WriteAllBytes(fakeExe, unsealed);
                Assert.False(ExecutableIntegrityVerifier.VerifyExecutable(fakeExe, false, out _, out _, out _, out _));

                // 3. Même si l'attaquant supprime .sha256, le slot interne scellé détecte toujours l'altération !
                File.Delete(fakeSha);
                Assert.False(ExecutableIntegrityVerifier.VerifyExecutable(fakeExe, false, out _, out _, out _, out _));
            }
            finally
            {
                try { Directory.Delete(tmpDir, true); } catch { }
            }
        }

        [Fact]
        public void AnomaliesEngine_Filter_DynamicallyFiltersAllCategoryCombinations_AndHandlesOver5000Items()
        {
            var root = new FolderNode { Name = "Root", FullPath = @"C:\Root" };
            var emptyDir = new FolderNode { Name = "EmptySub", FullPath = @"C:\Root\EmptySub", Parent = root };
            root.SubFolders.Add(emptyDir);

            // Génère > 5000 anomalies (6000 fichiers temporaires + 1 fichier vide + 1 chemin > 255 car.)
            for (int i = 0; i < 6000; i++)
            {
                root.DirectFiles.Add(new FileItem
                {
                    Name = "~$temp_" + i + ".tmp",
                    FullPath = @"C:\Root\~$temp_" + i + ".tmp",
                    Extension = ".tmp",
                    RawSize = 128,
                    AllocatedSize = 4096,
                    LastWriteTime = DateTime.Now
                });
            }
            root.DirectFiles.Add(new FileItem
            {
                Name = "empty.txt",
                FullPath = @"C:\Root\empty.txt",
                Extension = ".txt",
                RawSize = 0,
                AllocatedSize = 0,
                LastWriteTime = DateTime.Now
            });
            string longPath = @"C:\Root\" + new string('a', 260) + ".docx";
            root.DirectFiles.Add(new FileItem
            {
                Name = "long.docx",
                FullPath = longPath,
                Extension = ".docx",
                RawSize = 4096,
                AllocatedSize = 4096,
                LastWriteTime = DateTime.Now
            });
            root.AddSizeBubbleUp(6000L * 128 + 4096, 6001L * 4096, 6002, 1);

            var res = AnomaliesEngine.BuildAnomalies(root);
            Assert.Equal(1, res.EmptyFolderCount);
            Assert.Equal(1, res.EmptyFileCount);
            Assert.Equal(6000, res.TempFileCount);
            Assert.Equal(1, res.LongPathCount);
            Assert.Equal(6003, res.Items.Count); // Aucune troncature à 5000 !

            // Filtrage dynamique individuel et combiné
            Assert.Single(AnomaliesEngine.Filter(res.Items, true, false, false, false));
            Assert.Single(AnomaliesEngine.Filter(res.Items, false, true, false, false));
            Assert.Equal(6000, AnomaliesEngine.Filter(res.Items, false, false, true, false).Count);
            Assert.Single(AnomaliesEngine.Filter(res.Items, false, false, false, true));
            Assert.Equal(2, AnomaliesEngine.Filter(res.Items, true, true, false, false).Count);
            Assert.Empty(AnomaliesEngine.Filter(res.Items, false, false, false, false));
            Assert.Equal(6003, AnomaliesEngine.Filter(res.Items, true, true, true, true).Count);
        }

        [Fact]
        public void AnomaliesEngine_DetectsAccessDeniedFoldersAndFiles_AndExportsHtmlCsvReport()
        {
            var root = new FolderNode { Name = "Share", FullPath = @"C:\Share" };
            var deniedDir = new FolderNode
            {
                Name = "Confidentiel_RH",
                FullPath = @"C:\Share\Confidentiel_RH",
                Parent = root,
                AccessDenied = true,
                AccessDeniedWin32Error = 5,
                AccessDeniedReason = Scanner.FormatWin32AccessError(5)
            };
            var emptyDir = new FolderNode { Name = "DossierVide", FullPath = @"C:\Share\DossierVide", Parent = root };
            root.SubFolders.Add(deniedDir);
            root.SubFolders.Add(emptyDir);
            root.DirectFiles.Add(new FileItem
            {
                Name = "salaires.xlsx",
                FullPath = @"C:\Share\salaires.xlsx",
                Extension = ".xlsx",
                RawSize = 4096,
                AllocatedSize = 4096,
                LastWriteTime = DateTime.Now,
                AccessDenied = true,
                AccessDeniedReason = Scanner.FormatWin32AccessError(5)
            });
            root.AddSizeBubbleUp(4096, 4096, 1, 2);

            var res = AnomaliesEngine.BuildAnomalies(root);
            // Le dossier en accès refusé NE DOIT PAS être classé comme Dossier vide !
            Assert.Equal(1, res.EmptyFolderCount);
            Assert.Equal(2, res.AccessDeniedCount);
            Assert.Equal(1, res.AccessDeniedFolderCount);
            Assert.Equal(1, res.AccessDeniedFileCount);

            var onlyDenied = AnomaliesEngine.FilterByCategory(res.Items, "AccessDenied");
            Assert.Equal(2, onlyDenied.Count);
            var onlyEmpty = AnomaliesEngine.FilterByCategory(res.Items, "EmptyFolder");
            Assert.Single(onlyEmpty);
            Assert.Equal("DossierVide", onlyEmpty[0].Name);

            string tmpDir = Path.Combine(Path.GetTempPath(), "TG_Test_AccDenied_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmpDir);
            try
            {
                string csv = Path.Combine(tmpDir, "denied.csv");
                string html = Path.Combine(tmpDir, "denied.html");
                int cnt = AnomaliesEngine.ExportAccessDeniedReport(res, root.FullPath, csv, html);
                Assert.Equal(2, cnt);
                Assert.True(File.Exists(csv));
                Assert.True(File.Exists(html));
                string csvTxt = File.ReadAllText(csv);
                string htmlTxt = File.ReadAllText(html);
                Assert.Contains("Confidentiel_RH", csvTxt);
                Assert.Contains("salaires.xlsx", csvTxt);
                Assert.Contains("Content-Security-Policy", htmlTxt);
                Assert.Contains("Confidentiel_RH", htmlTxt);
                Assert.Contains("salaires.xlsx", htmlTxt);
            }
            finally
            {
                try { Directory.Delete(tmpDir, true); } catch { }
            }
        }

        [Fact]
        public void UpdateCheckerEngine_ParsesGitHubReleaseJson_ComparesVersions_AndEnforcesUrlWhitelist()
        {
            Assert.True(UpdateCheckerEngine.IsNewerVersion("1.0.0", "v1.0.1"));
            Assert.True(UpdateCheckerEngine.IsNewerVersion("1.0.0", "v1.2.0"));
            Assert.False(UpdateCheckerEngine.IsNewerVersion("1.0.0", "v1.0.0"));
            Assert.False(UpdateCheckerEngine.IsNewerVersion("1.2.0", "v1.1.9"));

            Assert.True(UpdateCheckerEngine.IsAllowedReleaseUrl("https://github.com/adon-lab/Treegauge/releases/tag/v1.0.1"));
            Assert.True(UpdateCheckerEngine.IsAllowedReleaseUrl("https://api.github.com/repos/adon-lab/Treegauge/releases/latest"));
            Assert.True(UpdateCheckerEngine.IsAllowedReleaseUrl("https://objects.githubusercontent.com/github-production-release-asset/123"));
            Assert.False(UpdateCheckerEngine.IsAllowedReleaseUrl("http://github.com/adon-lab/Treegauge/releases"));
            Assert.False(UpdateCheckerEngine.IsAllowedReleaseUrl("https://evil.example.com/Treegauge.exe"));
            Assert.False(UpdateCheckerEngine.IsAllowedReleaseUrl("https://github.com/other-user/OtherRepo/releases/tag/v2.0.0"));

            string sampleJson = @"{
              ""tag_name"": ""v1.1.0"",
              ""name"": ""TreeGauge 1.1.0"",
              ""draft"": false,
              ""prerelease"": false,
              ""html_url"": ""https://github.com/adon-lab/Treegauge/releases/tag/v1.1.0"",
              ""body"": ""- Nouvelles fonctionnalites\n- Corrections"",
              ""assets"": [
                { ""name"": ""TreeGauge_1.1.0_Net8.exe"", ""uploader"": { ""login"": ""adon-lab"", ""id"": 12345 }, ""size"": 78500000, ""browser_download_url"": ""https://github.com/adon-lab/Treegauge/releases/download/v1.1.0/TreeGauge_1.1.0_Net8.exe"" },
                { ""name"": ""TreeGauge_1.1.0_Net8.exe.sha256"", ""uploader"": { ""login"": ""adon-lab"", ""id"": 12345 }, ""size"": 90, ""browser_download_url"": ""https://github.com/adon-lab/Treegauge/releases/download/v1.1.0/TreeGauge_1.1.0_Net8.exe.sha256"" },
                { ""name"": ""malicious.exe"", ""uploader"": { ""login"": ""evil"" }, ""size"": 1000, ""browser_download_url"": ""https://evil.example.com/malicious.exe"" }
              ]
            }";
            var parsed = UpdateCheckerEngine.ParseGitHubReleaseJson(sampleJson, "1.0.0");
            Assert.True(parsed.Success);
            Assert.True(parsed.UpdateAvailable);
            Assert.Equal("1.1.0", parsed.LatestVersion);
            Assert.Equal(2, parsed.Assets.Count); // malicious.exe filtré par whitelist !
            UpdateReleaseAsset shaAsset;
            var bin = UpdateCheckerEngine.FindMatchingBinaryAsset(parsed, true, out shaAsset);
            Assert.NotNull(bin);
            Assert.NotNull(shaAsset);
            Assert.Equal("TreeGauge_1.1.0_Net8.exe", bin.Name);
            Assert.Equal("TreeGauge_1.1.0_Net8.exe.sha256", shaAsset.Name);
        }

        [Fact]
        public void FolderHealthEngine_ScoresAndRanksMostProfitableFoldersFirst()
        {
            var root = new FolderNode { Name = "Data", FullPath = @"C:\Data" };
            var cleanDir = new FolderNode { Name = "Actif_Propre", FullPath = @"C:\Data\Actif_Propre", Parent = root };
            var dirtyDir = new FolderNode { Name = "Archives_Sale", FullPath = @"C:\Data\Archives_Sale", Parent = root };
            root.SubFolders.Add(cleanDir);
            root.SubFolders.Add(dirtyDir);

            cleanDir.DirectFiles.Add(new FileItem
            {
                Name = "rapport_2026.pdf", FullPath = @"C:\Data\Actif_Propre\rapport_2026.pdf", Extension = ".pdf",
                RawSize = 10_000_000, AllocatedSize = 10_000_000, LastWriteTime = DateTime.Now.AddDays(-5)
            });

            // Dossier sale : vieux (> 4 ans) + doublon + fichier temporaire
            dirtyDir.DirectFiles.Add(new FileItem
            {
                Name = "backup.zip", FullPath = @"C:\Data\Archives_Sale\backup.zip", Extension = ".zip",
                RawSize = 50_000_000, AllocatedSize = 50_000_000, LastWriteTime = DateTime.Now.AddYears(-4)
            });
            dirtyDir.DirectFiles.Add(new FileItem
            {
                Name = "backup.zip", FullPath = @"C:\Data\Archives_Sale\copy_backup.zip", Extension = ".zip",
                RawSize = 50_000_000, AllocatedSize = 50_000_000, LastWriteTime = DateTime.Now.AddYears(-4)
            });
            dirtyDir.DirectFiles.Add(new FileItem
            {
                Name = "~$temp.tmp", FullPath = @"C:\Data\Archives_Sale\~$temp.tmp", Extension = ".tmp",
                RawSize = 5_000_000, AllocatedSize = 5_000_000, LastWriteTime = DateTime.Now.AddYears(-3)
            });

            var hRes = FolderHealthEngine.Analyze(root, 2, null);
            var cleanRow = hRes.Folders.Find(r => r.FolderName == "Actif_Propre");
            var dirtyRow = hRes.Folders.Find(r => r.FolderName == "Archives_Sale");
            Assert.NotNull(cleanRow);
            Assert.NotNull(dirtyRow);
            Assert.True(cleanRow.HealthScore >= 90);
            Assert.True(dirtyRow.HealthScore < 50);
            Assert.True(dirtyRow.PriorityScore > cleanRow.PriorityScore);
            Assert.True(dirtyRow.ReclaimableBytes >= 50_000_000);
        }

        [Fact]
        public void OwnersEngine_AccountsFor100PercentOfFiles_AndTracksLastEditor()
        {
            var root = new FolderNode { Name = "Projets", FullPath = @"C:\Projets", Owner = @"BUILTIN\Administrators" };
            var sub = new FolderNode { Name = "Finance", FullPath = @"C:\Projets\Finance", Parent = root, Owner = @"CORP\Alice" };

            sub.DirectFiles.Add(new FileItem
            {
                Name = "budget.xlsx", FullPath = @"C:\Projets\Finance\budget.xlsx", Extension = ".xlsx",
                RawSize = 1_000_000, AllocatedSize = 1_000_000,
                Owner = @"BUILTIN\Administrators", CreatedBy = "Alice Martin", LastModifiedBy = "Bob Leroy",
                LastWriteTime = DateTime.Now.AddDays(-5), LastAccessTime = DateTime.Now.AddDays(-2), OfficeMetaChecked = true
            });
            sub.DirectFiles.Add(new FileItem
            {
                Name = "notes.txt", FullPath = @"C:\Projets\Finance\notes.txt", Extension = ".txt",
                RawSize = 500_000, AllocatedSize = 500_000,
                Owner = @"BUILTIN\Administrators", CreatedBy = "Alice Martin", LastModifiedBy = "Claire Dupont",
                LastWriteTime = DateTime.Now.AddYears(-3), LastAccessTime = DateTime.Now.AddYears(-3), OfficeMetaChecked = true
            });
            // Fichier sans propriétaire humain (système / inconnu) — ne doit JAMAIS être perdu !
            root.DirectFiles.Add(new FileItem
            {
                Name = "system.dat", FullPath = @"C:\Projets\system.dat", Extension = ".dat",
                RawSize = 2_500_000, AllocatedSize = 2_500_000,
                Owner = @"NT AUTHORITY\SYSTEM", CreatedBy = "", LastModifiedBy = "",
                LastWriteTime = DateTime.Now.AddYears(-4), LastAccessTime = DateTime.Now.AddYears(-4), OfficeMetaChecked = true
            });
            root.DirectFiles.Add(new FileItem
            {
                Name = "unknown.bin", FullPath = @"C:\Projets\unknown.bin", Extension = ".bin",
                RawSize = 1_000_000, AllocatedSize = 1_000_000,
                Owner = "Inconnu", CreatedBy = "", LastModifiedBy = "",
                LastWriteTime = DateTime.Now.AddDays(-1), LastAccessTime = DateTime.Now.AddDays(-1), OfficeMetaChecked = true
            });

            root.SubFolders.Add(sub);
            sub.AddSizeBubbleUp(1_500_000, 1_500_000, 2, 0);
            root.AddSizeBubbleUp(3_500_000, 3_500_000, 2, 1);
            root.FinalizeTree();

            var rows = OwnersEngine.BuildOwnerQuotas(root, 2, "Creator", false);

            // Cohérence exacte : 100 % des fichiers et 100 % du volume doivent être comptabilisés
            Assert.Equal(4, root.TotalFilesCount);
            Assert.Equal(root.TotalFilesCount, rows.Sum(r => r.FilesCount));
            Assert.Equal(root.RawSize, rows.Sum(r => r.RawSize));
            Assert.InRange(rows.Sum(r => r.Percent), 99.9, 100.1);

            var aliceRow = rows.FirstOrDefault(r => r.Owner == "Alice Martin");
            Assert.NotNull(aliceRow);
            Assert.Equal(2, aliceRow.FilesCount);
            Assert.Equal("Bob Leroy", aliceRow.LastEditorName); // Enregistrement le plus récent (-5 jours vs -3 ans)
            Assert.Equal("Bob Leroy (+1)", aliceRow.LastEditorDisplay); // +1 autre éditeur distinct (Claire Dupont)

            var sysRow = rows.FirstOrDefault(r => r.Owner == OwnersEngine.UnattributedOwnerLabel);
            Assert.NotNull(sysRow);
            Assert.Equal(2, sysRow.FilesCount);
            Assert.Equal("—", sysRow.LastEditorDisplay);
        }

        [Fact]
        public async Task OwnersEngine_ColdYearsZero_IncludesAllFiles()
        {
            var root = CreateSampleTree();
            root.Owner = @"CORP\Alice";
            foreach (var f in root.DirectFiles) { f.Owner = @"CORP\Alice"; f.OfficeMetaChecked = true; }
            foreach (var sf in root.SubFolders)
            {
                sf.Owner = @"CORP\Alice";
                foreach (var f in sf.DirectFiles) { f.Owner = @"CORP\Alice"; f.OfficeMetaChecked = true; }
            }

            var job = OwnersEngine.StartAnalysisAsync(root, coldYears: 0, personMode: "Creator", useAccessDate: false, cacheKey: "k0");
            var res = await job.TaskHandle;

            Assert.Single(res.Rows);
            var row = res.Rows[0];
            Assert.Equal(3, res.TotalFilesScanned);
            Assert.Equal(3, row.FilesCount);
            Assert.Equal(row.FilesCount, row.ColdFilesCount);
            Assert.Equal(502_000_000L, row.RawSize);
            Assert.Equal(row.RawSize, row.ColdSize);
            Assert.Equal(100.0, row.ColdPercent);

            // Même avec onlyCold=true, coldYears=0 ("Tous les fichiers") retourne 100 % des fichiers
            var files = OwnersEngine.GetFilesFromIndex(res, row.Owner, onlyCold: true, coldYears: 0, useAccessDate: false);
            Assert.Equal(3, files.Count);
        }

        [Fact]
        public void Security_RuntimeConfig_DisablesUnsafeBinaryFormatter()
        {
            string cfgPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "TreeGauge.Wpf", "bin", "Release", "net8.0-windows", "win-x64", "TreeGauge.runtimeconfig.json"));
            if (!File.Exists(cfgPath)) return; // Skipped only in Debug-only run without Release build
            string json = File.ReadAllText(cfgPath);
            Assert.DoesNotContain("\"System.Runtime.Serialization.EnableUnsafeBinaryFormatterSerialization\": true", json);
            Assert.Contains("\"System.Runtime.Serialization.EnableUnsafeBinaryFormatterSerialization\": false", json);
        }

        [Fact]
        public void Security_Dpapi_StrictlyUsesCurrentUserScope()
        {
            Assert.Equal(0, NativeWindowsSecurity.DpapiFlagsUsed & NativeWindowsSecurity.CRYPTPROTECT_LOCAL_MACHINE);
            byte[] secret = System.Text.Encoding.UTF8.GetBytes("TreeGauge_CurrentUser_DPAPI_Check");
            byte[] salt = System.Text.Encoding.UTF8.GetBytes("TreeGauge.Test.Salt");
            byte[] enc = NativeWindowsSecurity.ProtectCurrentUser(secret, salt);
            byte[] dec = NativeWindowsSecurity.UnprotectCurrentUser(enc, salt);
            Assert.Equal(secret, dec);
        }

        [Fact]
        public void Security_SharePointCookies_NeverLeakInSanitizerExportsOrSnapshots()
        {
            const string fakeCookie = "FedAuth=SECRET_FEDAUTH_TOKEN_9981; rtFa=SECRET_RTFA_TOKEN_7742; SPOIDCRL=SECRET_SPO_3310";
            string[] leakInputs =
            {
                "HTTP 401 with Cookie: " + fakeCookie,
                "Redirect https://contoso.sharepoint.com/_forms/default.aspx?FedAuth=SECRET_FEDAUTH_TOKEN_9981",
                "Header Set-Cookie: rtFa=SECRET_RTFA_TOKEN_7742; HttpOnly",
                "SPOIDCRL=SECRET_SPO_3310 expired",
                "Authorization: Bearer SECRET_JWT_TOKEN_XYZ"
            };

            foreach (string raw in leakInputs)
            {
                Assert.True(HtmlJsSecurity.ContainsSensitiveAuthToken(raw));
                string sanitized = HtmlJsSecurity.SanitizeCookieLeak(raw);
                Assert.False(HtmlJsSecurity.ContainsSensitiveAuthToken(sanitized));
                Assert.DoesNotContain("SECRET_FEDAUTH_TOKEN_9981", sanitized);
                Assert.DoesNotContain("SECRET_RTFA_TOKEN_7742", sanitized);
                Assert.DoesNotContain("SECRET_SPO_3310", sanitized);
                Assert.DoesNotContain("SECRET_JWT_TOKEN_XYZ", sanitized);
            }

            // Vérifie que SharePointRestScanner.PrepareRoot ne place JAMAIS le cookie dans FolderNode / Snapshot / CSV / Prefs
            var urlInfo = SharePointHelper.ParseSharePointBrowserUrl("https://contoso.sharepoint.com/sites/Finance/Shared%20Documents");
            var spScanner = new SharePointRestScanner();
            var spRoot = spScanner.PrepareRoot(urlInfo, fakeCookie);
            spRoot.FinalizeTree();

            var snap = SnapshotDiffEngine.CaptureFromRoot(spRoot, "test", spRoot.Name);
            var ser = SafeJsonFactory.CreateSerializer();
            string serializedTreeAndPrefs = ser.Serialize(new UserPreferences()) + "|" +
                                            spRoot.FullPath + "|" + spRoot.Name + "|" + spRoot.Owner + "|" +
                                            snap.RootPath + "|" + snap.Label;

            Assert.DoesNotContain("FedAuth", serializedTreeAndPrefs, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("rtFa", serializedTreeAndPrefs, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("SECRET_FEDAUTH_TOKEN_9981", serializedTreeAndPrefs);
            Assert.DoesNotContain("SECRET_RTFA_TOKEN_7742", serializedTreeAndPrefs);
        }
    }
}
