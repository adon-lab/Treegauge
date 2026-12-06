using System;
using System.IO;
using TreeGaugeCore;
using Xunit;

namespace TreeGauge.Core.Tests
{
    public class MirrorSafetyEngineTests
    {
        [Fact]
        public void StrictLevel1Verification_Succeeds_WhenLevel1FolderIsRenamed_AndLivingFilesExist()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "tg_mirror_test_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            string srcLevel1 = Path.Combine(tempRoot, "Photos_Origine");
            string dstLevel1 = Path.Combine(tempRoot, "Archive_Photos_2026_Renommee");
            try
            {
                Directory.CreateDirectory(Path.Combine(srcLevel1, "2018", "Italie"));
                Directory.CreateDirectory(Path.Combine(dstLevel1, "2018", "Italie"));

                // Fichiers archivés présents à la source et dans l'archive (sous un nom de dossier niveau 1 différent)
                File.WriteAllText(Path.Combine(srcLevel1, "2018", "Italie", "img1.jpg"), "DATA_IMAGE_ONE_123456");
                File.WriteAllText(Path.Combine(dstLevel1, "2018", "Italie", "img1.jpg"), "DATA_IMAGE_ONE_123456");
                File.WriteAllText(Path.Combine(srcLevel1, "root_old.txt"), "OLD_ROOT_FILE");
                File.WriteAllText(Path.Combine(dstLevel1, "root_old.txt"), "OLD_ROOT_FILE");

                // Fichier vivant uniquement présent à la source (ne doit jamais bloquer ni être listé pour suppression)
                File.WriteAllText(Path.Combine(srcLevel1, "2018", "Italie", "vivant.docx"), "LIVING_DOCUMENT");

                // Fichiers métadonnées TreeGauge à la racine de l'archive (doivent être ignorés)
                File.WriteAllText(Path.Combine(dstLevel1, "index_miroir_test.html"), "<html></html>");
                File.WriteAllText(Path.Combine(dstLevel1, "Restaurer_Archive_20260101.ps1"), "# ps1");

                var job = MirrorSafetyEngine.StartStrictLevel1Verification(srcLevel1, dstLevel1, false);
                var res = job.TaskHandle.GetAwaiter().GetResult();

                Assert.True(res.IsStrictlyIdentical);
                Assert.True(res.Level1NamesDiffer);
                Assert.Equal(2, res.TotalDestFiles);
                Assert.Equal(2, res.VerifiedIdenticalCount);
                Assert.Equal(0, res.MissingInSourceCount);
                Assert.Equal(0, res.SizeMismatchCount);
                Assert.Equal(0, res.HashMismatchCount);
                Assert.Equal(2, res.VerifiedPairs.Count);
            }
            finally
            {
                try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true); } catch { }
            }
        }

        [Fact]
        public void StrictLevel1Verification_Blocks_WhenSingleByteDiffers()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "tg_mirror_diff_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            string srcLevel1 = Path.Combine(tempRoot, "SourceA");
            string dstLevel1 = Path.Combine(tempRoot, "ArchiveB");
            try
            {
                Directory.CreateDirectory(Path.Combine(srcLevel1, "sub"));
                Directory.CreateDirectory(Path.Combine(dstLevel1, "sub"));
                File.WriteAllText(Path.Combine(srcLevel1, "sub", "doc.bin"), "ABCDEF1234");
                File.WriteAllText(Path.Combine(dstLevel1, "sub", "doc.bin"), "ABCDEF1235");

                var job = MirrorSafetyEngine.StartStrictLevel1Verification(srcLevel1, dstLevel1, false);
                var res = job.TaskHandle.GetAwaiter().GetResult();

                Assert.False(res.IsStrictlyIdentical);
                Assert.Equal(1, res.HashMismatchCount);
                Assert.Equal(0, res.VerifiedIdenticalCount);
                Assert.Single(res.Anomalies);
            }
            finally
            {
                try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true); } catch { }
            }
        }

        [Fact]
        public void CopyOnlyRestore_PreservesArchiveIntact_AndSkipsExistingWhenRequested()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "tg_restore_test_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            string archLevel1 = Path.Combine(tempRoot, "Archive_Lot1");
            string targetLevel1 = Path.Combine(tempRoot, "Restauration");
            try
            {
                Directory.CreateDirectory(Path.Combine(archLevel1, "2019", "Proj"));
                Directory.CreateDirectory(Path.Combine(targetLevel1, "2019", "Proj"));

                string archFile1 = Path.Combine(archLevel1, "2019", "Proj", "a.txt");
                string archFile2 = Path.Combine(archLevel1, "2019", "Proj", "b.txt");
                File.WriteAllText(archFile1, "CONTENT_A");
                File.WriteAllText(archFile2, "CONTENT_B");
                File.WriteAllText(Path.Combine(archLevel1, "index_miroir_demo.html"), "<html></html>");

                // a.txt existe déjà dans la cible avec un contenu existant -> ne doit PAS être écrasé si overwriteIfDifferent=false
                string targetFile1 = Path.Combine(targetLevel1, "2019", "Proj", "a.txt");
                string targetFile2 = Path.Combine(targetLevel1, "2019", "Proj", "b.txt");
                File.WriteAllText(targetFile1, "EXISTING_LOCAL_DATA");

                var job = MirrorSafetyEngine.StartCopyOnlyRestore(archLevel1, targetLevel1, false, false);
                var res = job.TaskHandle.GetAwaiter().GetResult();

                Assert.Equal(2, res.TotalArchiveFiles);
                Assert.Equal(1, res.RestoredCount);
                Assert.Equal(1, res.SkippedExistingCount);
                Assert.Equal(0, res.ErrorCount);
                Assert.True(File.Exists(archFile1) && File.Exists(archFile2)); // Archive 100 % intacte (copie uniquement)
                Assert.Equal("EXISTING_LOCAL_DATA", File.ReadAllText(targetFile1));
                Assert.Equal("CONTENT_B", File.ReadAllText(targetFile2));
                Assert.False(File.Exists(Path.Combine(targetLevel1, "index_miroir_demo.html"))); // Métadonnées ignorées
            }
            finally
            {
                try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true); } catch { }
            }
        }

        [Fact]
        public void ComputeMirrorEffectiveDestRoot_CreatesFolderA_AndAvoidsDuplication()
        {
            Assert.Equal(@"E:\Archives\Nintendo", ArchiveActionEngine.ComputeMirrorEffectiveDestRoot(@"C:\Users\Arnaud\Downloads\Nintendo", @"E:\Archives"));
            Assert.Equal(@"E:\Archives\Nintendo", ArchiveActionEngine.ComputeMirrorEffectiveDestRoot(@"C:\Users\Arnaud\Downloads\Nintendo", @"E:\Archives\Nintendo"));
            Assert.Equal(@"E:\Archives\Disque_D", ArchiveActionEngine.ComputeMirrorEffectiveDestRoot(@"D:\", @"E:\Archives"));
        }

        [Fact]
        public void CopyOnlyRestoreFromManifest_CreatesFolderA_AndPreservesExactHierarchy()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "tg_man_restore_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            string archFolderA = Path.Combine(tempRoot, "Archives", "Nintendo");
            string restoreParent = Path.Combine(tempRoot, "Restauration_Secours");
            try
            {
                Directory.CreateDirectory(Path.Combine(archFolderA, "2020", "Saves"));
                string f1 = Path.Combine(archFolderA, "2020", "Saves", "zelda.sav");
                string f2 = Path.Combine(archFolderA, "readme.txt");
                File.WriteAllText(f1, "SAVE_DATA_12345");
                File.WriteAllText(f2, "README_NINTENDO");

                string orig1 = Path.Combine(@"C:\Users\Arnaud\Downloads\Nintendo", "2020", "Saves", "zelda.sav");
                string orig2 = Path.Combine(@"C:\Users\Arnaud\Downloads\Nintendo", "readme.txt");

                string manifestPath = Path.Combine(archFolderA, "TreeGauge_Archive_Manifest_20261128_213000.csv");
                File.WriteAllLines(manifestPath, new[]
                {
                    "DateHeure;Mode;CheminOrigine;CheminArchive;TailleOctets;Statut;Detail",
                    "2026-11-28 21:30:00;Copie;\"" + orig1 + "\";\"" + f1 + "\";15;OK;",
                    "2026-11-28 21:30:00;Copie;\"" + orig2 + "\";\"" + f2 + "\";15;OK;"
                }, new System.Text.UTF8Encoding(true));

                var plan = MirrorSafetyEngine.ParseMirrorManifestCsv(manifestPath, false);
                Assert.Equal("Nintendo", plan.RootFolderName);
                Assert.Equal(2, plan.TotalFiles);

                var job = MirrorSafetyEngine.StartCopyOnlyRestoreFromManifest(plan, restoreParent, false, false, false);
                var res = job.TaskHandle.GetAwaiter().GetResult();

                Assert.Equal(2, res.RestoredCount);
                Assert.Equal(0, res.ErrorCount);
                // Le dossier "Nintendo" (dossier A) est bien créé dans restoreParent avec l'arborescence exacte !
                string expectedRoot = Path.Combine(restoreParent, "Nintendo");
                Assert.Equal(expectedRoot, res.TargetRoot);
                Assert.True(File.Exists(Path.Combine(expectedRoot, "2020", "Saves", "zelda.sav")));
                Assert.True(File.Exists(Path.Combine(expectedRoot, "readme.txt")));
                // Archive intacte (copie uniquement)
                Assert.True(File.Exists(f1) && File.Exists(f2));
            }
            finally
            {
                try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true); } catch { }
            }
        }

        [Fact]
        public void GuidedCopyArchive_CreatesTimestampedFolderA_SkipsTempNoise_AndWritesCsvAndManifest()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "tg_guided_test_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            string srcFolderA = Path.Combine(tempRoot, "Dossier_Compta");
            string tempDestParent = Path.Combine(tempRoot, "Zone_Temp");
            try
            {
                Directory.CreateDirectory(Path.Combine(srcFolderA, "2020"));
                Directory.CreateDirectory(tempDestParent);

                string oldDoc = Path.Combine(srcFolderA, "2020", "bilan.pdf");
                string thumbs = Path.Combine(srcFolderA, "2020", "Thumbs.db");
                string deskIni = Path.Combine(srcFolderA, "desktop.ini");
                string tmpFile = Path.Combine(srcFolderA, "~$brouillon.docx");
                string recentDoc = Path.Combine(srcFolderA, "2020", "recent.pdf");

                File.WriteAllText(oldDoc, "PDF_ARCHIVE_DATA_2020");
                File.WriteAllText(thumbs, "THUMBS_NOISE");
                File.WriteAllText(deskIni, "[.ShellClassInfo]");
                File.WriteAllText(tmpFile, "TEMP_LOCK");
                File.WriteAllText(recentDoc, "RECENT_2026");

                DateTime oldDt = DateTime.Now.AddYears(-3);
                File.SetLastWriteTime(oldDoc, oldDt);
                File.SetLastWriteTime(thumbs, oldDt);
                File.SetLastWriteTime(deskIni, oldDt);
                File.SetLastWriteTime(tmpFile, oldDt);

                var sc = new Scanner();
                using var cts = new System.Threading.CancellationTokenSource();
                var scanRes = sc.StartScanAsync(srcFolderA, cts.Token).GetAwaiter().GetResult();
                scanRes.Root.FinalizeTree();

                var prev = MirrorSafetyEngine.BuildGuidedArchivePreview(scanRes.Root, 24, false, true, false);
                Assert.Equal(1, prev.ArchiveFilesCount);
                Assert.Equal(3, prev.SkippedTempFilesCount); // Thumbs.db + desktop.ini + ~$brouillon.docx
                Assert.Equal(1, prev.LivingFilesCount);      // recent.pdf

                DateTime stampDt = new DateTime(2026, 11, 29, 10, 15, 0);
                var copyJob = MirrorSafetyEngine.StartGuidedCopyArchive(prev, tempDestParent, stampDt, false);
                var copyRes = copyJob.TaskHandle.GetAwaiter().GetResult();

                Assert.Equal(1, copyRes.SucceededCount);
                Assert.Equal(0, copyRes.ErrorCount);
                Assert.EndsWith(@"A261129_1015\Dossier_Compta", copyRes.ArchivedFolderARoot);
                Assert.EndsWith(@"A261129_1015\D", MirrorSafetyEngine.ComputeTimestampedArchiveFolderA(@"D:\", @"C:\temp", new DateTime(2026, 11, 29, 10, 15, 0)));
                Assert.True(File.Exists(copyRes.RestoreScriptPath));
                string psRestoreTxt = File.ReadAllText(copyRes.RestoreScriptPath);
                Assert.Contains("robocopy.exe", psRestoreTxt, StringComparison.OrdinalIgnoreCase);
                Assert.True(File.Exists(Path.Combine(copyRes.ArchivedFolderARoot, "2020", "bilan.pdf")));
                Assert.False(File.Exists(Path.Combine(copyRes.ArchivedFolderARoot, "2020", "Thumbs.db")));
                Assert.False(File.Exists(Path.Combine(copyRes.ArchivedFolderARoot, "desktop.ini")));
                Assert.True(File.Exists(copyRes.ArchivedDataCsvPath));
                Assert.True(File.Exists(copyRes.ManifestCsvPath));
                Assert.True(File.Exists(copyRes.HtmlIndexPath));
                Assert.True(File.Exists(copyRes.RestoreScriptPath));

                // Vérifie que l'index HTML Azure recherche bien dossiers + fichiers, respecte la CSP et ne contient aucune fuite Dirzilla
                string htmlIdx = File.ReadAllText(copyRes.HtmlIndexPath);
                Assert.Contains("Content-Security-Policy", htmlIdx);
                Assert.Contains("const DIRS=", htmlIdx);
                Assert.Contains("const FILES=", htmlIdx);
                Assert.Contains("Dossier_Compta/2020", htmlIdx);
                Assert.Contains("bilan.pdf", htmlIdx);
                Assert.DoesNotContain("dirzilla", htmlIdx, StringComparison.OrdinalIgnoreCase);

                // Étape 4 : Vérification stricte SHA-256 à partir du niveau 1 (Dossier_Compta)
                var verJob = MirrorSafetyEngine.StartStrictLevel1Verification(srcFolderA, copyRes.ArchivedFolderARoot, false);
                var verRes = verJob.TaskHandle.GetAwaiter().GetResult();
                Assert.True(verRes.IsStrictlyIdentical);
                Assert.Equal(1, verRes.VerifiedIdenticalCount);

                // Test suppression des dossiers vides bottom-up (y compris dossier imbriqué vide)
                Directory.CreateDirectory(Path.Combine(srcFolderA, "Vide1", "Vide2"));
                int removedEmpty = MirrorSafetyEngine.RemoveEmptyDirectoriesBottomUp(srcFolderA, false);
                Assert.Equal(2, removedEmpty);
                Assert.False(Directory.Exists(Path.Combine(srcFolderA, "Vide1")));
                Assert.True(Directory.Exists(srcFolderA));

                // Test validation post-restauration identique à l'état d'avant archivage (avec triple sceau SHA-256)
                string restoreDest = Path.Combine(tempRoot, "Restauration_Validee");
                var manPlan = MirrorSafetyEngine.ParseMirrorManifestCsv(copyRes.ManifestCsvPath, false);
                Assert.Equal(1, manPlan.SealedSha256Count);
                Assert.Equal(64, (manPlan.Entries[0].ExpectedSha256 ?? "").Length);
                var restJob = MirrorSafetyEngine.StartCopyOnlyRestoreFromManifest(manPlan, restoreDest, false, false, false);
                var restRes = restJob.TaskHandle.GetAwaiter().GetResult();
                Assert.Equal(1, restRes.RestoredCount);

                var postValJob = MirrorSafetyEngine.StartPostRestoreValidation(manPlan, restRes.TargetRoot, false, false);
                var postValRes = postValJob.TaskHandle.GetAwaiter().GetResult();
                Assert.True(postValRes.IsStrictlyIdentical);
                Assert.Equal(1, postValRes.VerifiedIdenticalCount);

                // Test détection de corruption de l'archive dans le temps (même taille, 1 octet altéré) via Sha256Origine du manifeste
                string archivedPdf = manPlan.Entries[0].ArchivePath;
                byte[] bytes = File.ReadAllBytes(archivedPdf);
                bytes[0] = (byte)(bytes[0] ^ 0xFF);
                File.WriteAllBytes(archivedPdf, bytes);
                File.WriteAllBytes(Path.Combine(restRes.TargetRoot, "2020", "bilan.pdf"), bytes); // même si restauré == archive corrompue!
                var tamperedValJob = MirrorSafetyEngine.StartPostRestoreValidation(manPlan, restRes.TargetRoot, false, false);
                var tamperedValRes = tamperedValJob.TaskHandle.GetAwaiter().GetResult();
                Assert.False(tamperedValRes.IsStrictlyIdentical);
                Assert.Equal(1, tamperedValRes.HashMismatchCount);
                Assert.Contains("manifeste", tamperedValRes.Anomalies[0].Reason, StringComparison.OrdinalIgnoreCase);

                // Partage réseau UNC autorisé par ValidateEnterpriseStorageDestination
                string reason;
                Assert.True(MirrorSafetyEngine.ValidateEnterpriseStorageDestination(@"\\ServeurFichiers\PartageMetier\Archives", false, out reason));
            }
            finally
            {
                try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true); } catch { }
            }
        }

        [Fact]
        public void ValidateEnterpriseStorageDestination_BlocksOneDriveSharePointCloudWebDavAndUrls_AllowsLocalAndCorporateUnc()
        {
            string reason;

            // Autorisés : disque local interne non synchronisé & partage réseau SMB UNC interne
            Assert.True(MirrorSafetyEngine.ValidateEnterpriseStorageDestination(Path.GetTempPath(), false, out reason), reason);
            Assert.True(MirrorSafetyEngine.ValidateEnterpriseStorageDestination(@"\\ServeurFichiers\PartageMetier\Archives", false, out reason), reason);
            Assert.True(MirrorSafetyEngine.ValidateEnterpriseStorageDestination(@"\\10.10.20.5\Data\Compta", true, out reason), reason);

            // Bloqués : OneDrive, SharePoint, Google Drive, Dropbox, iCloud, Box, WebDAV, Azure File/Blob, URLs, chemins relatifs
            string[] blockedPaths = new string[]
            {
                @"C:\Users\TestUser\OneDrive\Documents",
                @"C:\Users\TestUser\OneDrive - Entreprise SA\Archives",
                @"C:\Users\TestUser\SharePoint - Finance\Docs",
                @"C:\Users\TestUser\Google Drive\Backup",
                @"C:\Users\TestUser\Dropbox\Export",
                @"C:\Users\TestUser\iCloud Drive\Data",
                @"C:\Users\TestUser\Box Sync\Client",
                @"https://contoso.sharepoint.com/sites/finance",
                @"http://example.com/upload",
                @"storageexplorer://v=2&accountid=test",
                @"\\contoso.sharepoint.com@SSL\DavWWWRoot\sites\finance",
                @"\\myacct.file.core.windows.net\archives",
                @"\\myacct.blob.core.windows.net\container",
                @"\\ServeurFichiers",
                @"relative\folder\path"
            };

            for (int i = 0; i < blockedPaths.Length; i++)
            {
                bool ok = MirrorSafetyEngine.ValidateEnterpriseStorageDestination(blockedPaths[i], false, out reason);
                Assert.False(ok, "Expected BLOCKED for: " + blockedPaths[i]);
                Assert.False(string.IsNullOrWhiteSpace(reason));
            }
        }

        [Fact]
        public void GenerateGuidedSimulationReport_ProducesBeforeAfterHtmlAndCsv_WithoutCopyingSourceFiles()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "tg_sim_test_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            string srcRoot = Path.Combine(tempRoot, "Projet_RH");
            string destRoot = Path.Combine(tempRoot, "Zone_Validation");
            try
            {
                Directory.CreateDirectory(Path.Combine(srcRoot, "2019_Clos"));
                Directory.CreateDirectory(Path.Combine(srcRoot, "2026_Actif"));
                Directory.CreateDirectory(destRoot);

                string oldF = Path.Combine(srcRoot, "2019_Clos", "contrat_2019.pdf");
                string newF = Path.Combine(srcRoot, "2026_Actif", "budget_2026.xlsx");
                File.WriteAllText(oldF, "ARCHIVE_CANDIDATE_2019");
                File.WriteAllText(newF, "LIVING_ACTIVE_DATA_2026");
                File.SetLastWriteTime(oldF, DateTime.Now.AddYears(-4));

                var sc = new Scanner();
                using var cts = new System.Threading.CancellationTokenSource();
                var sr = sc.StartScanAsync(srcRoot, cts.Token).GetAwaiter().GetResult();
                sr.Root.FinalizeTree();

                var prev = MirrorSafetyEngine.BuildGuidedArchivePreview(sr.Root, 24, false, true, false);
                var sim = MirrorSafetyEngine.GenerateGuidedSimulationReport(prev, destRoot, new DateTime(2026, 11, 29, 11, 0, 0), false);

                Assert.Equal(2, sim.BeforeTotalFiles);
                Assert.Equal(1, sim.ArchiveFilesCount);
                Assert.Equal(1, sim.AfterRemainingFiles);
                Assert.Equal(1, sim.FoldersEmptiedCount); // 2019_Clos sera 100% vidé
                Assert.True(File.Exists(sim.CsvPath));
                Assert.True(File.Exists(sim.HtmlPath));

                // Aucun fichier réel n'a été copié dans Archive ...
                Assert.False(Directory.Exists(MirrorSafetyEngine.ComputeTimestampedBatchDir(destRoot, new DateTime(2026, 11, 29, 11, 0, 0))));

                string csv = File.ReadAllText(sim.CsvPath);
                string html = File.ReadAllText(sim.HtmlPath);
                Assert.Contains("contrat_2019.pdf", csv);
                Assert.DoesNotContain("budget_2026.xlsx", csv);
                Assert.Contains("Content-Security-Policy", html);
                Assert.Contains("2019_Clos", html);
                Assert.Contains("2026_Actif", html);
                Assert.Contains("contrat_2019.pdf", html);
                Assert.DoesNotContain("dirzilla", html, StringComparison.OrdinalIgnoreCase);

                // DLP : bloque une simulation vers OneDrive
                Assert.Throws<InvalidOperationException>(() =>
                    MirrorSafetyEngine.GenerateGuidedSimulationReport(prev, @"C:\Users\Test\OneDrive\Sim", DateTime.Now, false));
            }
            finally
            {
                try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true); } catch { }
            }
        }

        [Fact]
        public void ArchiveAndRestore_ConflictResolver_HandlesSkipOverwriteAndApplyToAll()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "tg_conf_test_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            string srcRoot = Path.Combine(tempRoot, "Compta");
            string archDest = Path.Combine(tempRoot, "Archives");
            string restDest = Path.Combine(tempRoot, "Restaure");
            try
            {
                Directory.CreateDirectory(srcRoot);
                Directory.CreateDirectory(archDest);
                Directory.CreateDirectory(restDest);

                string f1 = Path.Combine(srcRoot, "a.txt");
                string f2 = Path.Combine(srcRoot, "b.txt");
                File.WriteAllText(f1, "SRC_A_NEW");
                File.WriteAllText(f2, "SRC_B_NEW");
                File.SetLastWriteTime(f1, DateTime.Now.AddYears(-3));
                File.SetLastWriteTime(f2, DateTime.Now.AddYears(-3));

                var sc = new Scanner();
                using var cts = new System.Threading.CancellationTokenSource();
                var sr = sc.StartScanAsync(srcRoot, cts.Token).GetAwaiter().GetResult();
                sr.Root.FinalizeTree();
                var prev = MirrorSafetyEngine.BuildGuidedArchivePreview(sr.Root, 24, false, true, false);

                DateTime stamp = new DateTime(2026, 11, 29, 11, 20, 0);
                string plannedArchA = MirrorSafetyEngine.ComputeTimestampedArchiveFolderA(srcRoot, archDest, stamp);
                Directory.CreateDirectory(plannedArchA);
                File.WriteAllText(Path.Combine(plannedArchA, "a.txt"), "EXISTING_OLD_A");
                File.WriteAllText(Path.Combine(plannedArchA, "b.txt"), "EXISTING_OLD_B");

                // 1. Archivage avec SkipAll : appelé 1 seule fois (Appliquer à tous), aucun écrasement
                int archCalls = 0;
                var jSkip = MirrorSafetyEngine.StartGuidedCopyArchive(prev, archDest, stamp, false, info =>
                {
                    archCalls++;
                    return FileConflictChoice.SkipAll;
                });
                var rSkip = jSkip.TaskHandle.GetAwaiter().GetResult();
                Assert.Equal(1, archCalls);
                Assert.Equal(2, rSkip.SkippedExistingCount);
                Assert.Equal("EXISTING_OLD_A", File.ReadAllText(Path.Combine(plannedArchA, "a.txt")));
                Assert.Equal("EXISTING_OLD_B", File.ReadAllText(Path.Combine(plannedArchA, "b.txt")));

                // 2. Archivage avec OverwriteAll : appelé 1 seule fois (Appliquer à tous), les 2 fichiers sont écrasés
                archCalls = 0;
                var jOvw = MirrorSafetyEngine.StartGuidedCopyArchive(prev, archDest, stamp, false, info =>
                {
                    archCalls++;
                    return FileConflictChoice.OverwriteAll;
                });
                var rOvw = jOvw.TaskHandle.GetAwaiter().GetResult();
                Assert.Equal(1, archCalls);
                Assert.Equal(2, rOvw.SucceededCount);
                Assert.Equal("SRC_A_NEW", File.ReadAllText(Path.Combine(plannedArchA, "a.txt")));
                Assert.Equal("SRC_B_NEW", File.ReadAllText(Path.Combine(plannedArchA, "b.txt")));

                // 3. Restauration : 1er fichier Ignorer, 2e fichier Écraser
                string restA = Path.Combine(restDest, "Compta");
                Directory.CreateDirectory(restA);
                File.WriteAllText(Path.Combine(restA, "a.txt"), "KEEP_ME");
                File.WriteAllText(Path.Combine(restA, "b.txt"), "REPLACE_ME");
                var plan = MirrorSafetyEngine.ParseMirrorManifestCsv(rOvw.ManifestCsvPath, false);
                int restCalls = 0;
                var jRest = MirrorSafetyEngine.StartCopyOnlyRestoreFromManifest(plan, restDest, false, false, false, info =>
                {
                    restCalls++;
                    return info.DestPath.EndsWith("a.txt", StringComparison.OrdinalIgnoreCase)
                        ? FileConflictChoice.Skip
                        : FileConflictChoice.Overwrite;
                });
                var rRest = jRest.TaskHandle.GetAwaiter().GetResult();
                Assert.Equal(2, restCalls);
                Assert.Equal(1, rRest.SkippedExistingCount);
                Assert.Equal(1, rRest.RestoredCount);
                Assert.Equal("KEEP_ME", File.ReadAllText(Path.Combine(restA, "a.txt")));
                Assert.Equal("SRC_B_NEW", File.ReadAllText(Path.Combine(restA, "b.txt")));
            }
            finally
            {
                try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true); } catch { }
            }
        }

        [Fact]
        public void ArchiveHistoryStore_PersistsUpdatesAndExportsCsv_WithDlpEnforcement()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "tg_hist_test_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                Directory.CreateDirectory(tempRoot);
                string storePath = Path.Combine(tempRoot, "TreeGauge_ArchiveHistory.json");

                var e1 = new ArchiveHistoryEntry
                {
                    Id = "arch001",
                    Timestamp = "2026-11-29 11:00:00",
                    OperationType = "Archivage",
                    FolderName = "Compta_2020",
                    SourcePath = @"D:\Partage\Compta_2020",
                    ArchivePath = @"D:\Archives\Archive 2026-11-29_11h00\Compta_2020",
                    CriterionLabel = "Non modifiés > 2 an(s)",
                    FilesCount = 120,
                    BytesArchived = 52428800,
                    Sha256Status = "En attente",
                    StatusLabel = "Copié"
                };
                ArchiveHistoryStore.Upsert(e1, storePath);

                // Mise à jour du même ID après vérification SHA-256 et nettoyage source
                e1.Sha256Status = "Validé 100 %";
                e1.SourceCleaned = true;
                e1.SourceCleanedFiles = 120;
                e1.SourceCleanedEmptyDirs = 4;
                e1.ReclaimedBytes = 52428800;
                e1.StatusLabel = "Archivé, Vérifié & Source nettoyée";
                ArchiveHistoryStore.Upsert(e1, storePath);

                var loaded = ArchiveHistoryStore.Load(storePath);
                Assert.Single(loaded);
                Assert.Equal("Validé 100 %", loaded[0].Sha256Status);
                Assert.True(loaded[0].SourceCleaned);
                Assert.Equal(52428800, loaded[0].ReclaimedBytes);

                // Export CSV sur disque interne autorisé
                string csvOut = Path.Combine(tempRoot, "suivi.csv");
                ArchiveHistoryStore.ExportToCsv(loaded, csvOut, false);
                Assert.True(File.Exists(csvOut));
                string csvTxt = File.ReadAllText(csvOut);
                Assert.Contains("Compta_2020", csvTxt);
                Assert.Contains("Validé 100 %", csvTxt);

                // Export CSV vers OneDrive bloqué par DLP
                Assert.Throws<InvalidOperationException>(() =>
                    ArchiveHistoryStore.ExportToCsv(loaded, @"C:\Users\Test\OneDrive\suivi.csv", false));
            }
            finally
            {
                try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true); } catch { }
            }
        }

        [Fact]
        public void ParallelSha256Verification_UsesCopiedSeals_DetectsArchiveAndSourceChanges()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "tg_parsha_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            string srcRoot = Path.Combine(tempRoot, "Dossier_Source");
            string archDest = Path.Combine(tempRoot, "Archives");
            string restDest = Path.Combine(tempRoot, "Restaure");
            try
            {
                Directory.CreateDirectory(srcRoot);
                Directory.CreateDirectory(archDest);
                Directory.CreateDirectory(restDest);

                for (int i = 0; i < 20; i++)
                {
                    string sub = Path.Combine(srcRoot, "Lot_" + (i % 4));
                    Directory.CreateDirectory(sub);
                    string f = Path.Combine(sub, "doc_" + i.ToString("00") + ".bin");
                    byte[] payload = new byte[4096 + i * 257];
                    for (int b = 0; b < payload.Length; b++) payload[b] = (byte)((i * 31 + b) & 0xFF);
                    File.WriteAllBytes(f, payload);
                    File.SetLastWriteTime(f, DateTime.Now.AddYears(-3));
                }

                var sc = new Scanner();
                using var cts = new System.Threading.CancellationTokenSource();
                var sr = sc.StartScanAsync(srcRoot, cts.Token).GetAwaiter().GetResult();
                sr.Root.FinalizeTree();

                var prev = MirrorSafetyEngine.BuildGuidedArchivePreview(sr.Root, 24, false, true, false);
                var copyJob = MirrorSafetyEngine.StartGuidedCopyArchive(prev, archDest, new DateTime(2026, 11, 29, 17, 10, 0), false);
                var copyRes = copyJob.TaskHandle.GetAwaiter().GetResult();

                Assert.Equal(20, copyRes.SucceededCount);
                Assert.Equal(20, copyRes.CopiedSeals.Count);
                foreach (var kv in copyRes.CopiedSeals)
                    Assert.Equal(64, kv.Value.Sha256Hex.Length);

                // 1. Vérification parallèle avec scellés pré-calculés : 100 % identique
                var vOk = MirrorSafetyEngine.StartStrictLevel1Verification(copyRes.SourceRoot, copyRes.ArchivedFolderARoot, false, copyRes.CopiedSeals)
                    .TaskHandle.GetAwaiter().GetResult();
                Assert.True(vOk.IsStrictlyIdentical);
                Assert.Equal(20, vOk.VerifiedIdenticalCount);
                Assert.Equal(0, vOk.HashMismatchCount);

                // 2. Corruption d'1 octet dans l'archive : détectée même avec scellés pré-calculés
                string archTarget = Path.Combine(copyRes.ArchivedFolderARoot, "Lot_1", "doc_05.bin");
                byte[] origBytes = File.ReadAllBytes(archTarget);
                byte[] badBytes = (byte[])origBytes.Clone();
                badBytes[10] ^= 0xFF;
                File.WriteAllBytes(archTarget, badBytes);

                var vBadArch = MirrorSafetyEngine.StartStrictLevel1Verification(copyRes.SourceRoot, copyRes.ArchivedFolderARoot, false, copyRes.CopiedSeals)
                    .TaskHandle.GetAwaiter().GetResult();
                Assert.False(vBadArch.IsStrictlyIdentical);
                Assert.Equal(1, vBadArch.HashMismatchCount);

                // Restaure l'archive propre, puis modifie la source (même taille + date modifiée) -> le scellé est invalidé et la divergence détectée
                File.WriteAllBytes(archTarget, origBytes);
                string srcTarget = Path.Combine(copyRes.SourceRoot, "Lot_1", "doc_05.bin");
                File.WriteAllBytes(srcTarget, badBytes);
                File.SetLastWriteTimeUtc(srcTarget, DateTime.UtcNow);

                var vBadSrc = MirrorSafetyEngine.StartStrictLevel1Verification(copyRes.SourceRoot, copyRes.ArchivedFolderARoot, false, copyRes.CopiedSeals)
                    .TaskHandle.GetAwaiter().GetResult();
                Assert.False(vBadSrc.IsStrictlyIdentical);
                Assert.Equal(1, vBadSrc.HashMismatchCount);

                // 3. Restauration + validation parallèle post-restauration (20/20 conformes)
                var plan = MirrorSafetyEngine.ParseMirrorManifestCsv(copyRes.ManifestCsvPath, false);
                var restRes = MirrorSafetyEngine.StartCopyOnlyRestoreFromManifest(plan, restDest, false, true, false)
                    .TaskHandle.GetAwaiter().GetResult();
                Assert.Equal(20, restRes.RestoredCount);

                var valRes = MirrorSafetyEngine.StartPostRestoreValidation(plan, restRes.TargetRoot, false, false)
                    .TaskHandle.GetAwaiter().GetResult();
                Assert.True(valRes.IsStrictlyIdentical);
                Assert.Equal(20, valRes.VerifiedIdenticalCount);

                // 4. Suppression TOTALE du dossier source d'origine : la vérification SHA-256 sur l'archive via scellés ET manifeste CSV reste 100 % fonctionnelle
                Directory.Delete(srcRoot, true);
                Assert.False(Directory.Exists(srcRoot));

                var vSealsAfterDel = MirrorSafetyEngine.StartArchiveIntegrityFromSeals(copyRes.ArchivedFolderARoot, copyRes.CopiedSeals, false)
                    .TaskHandle.GetAwaiter().GetResult();
                Assert.True(vSealsAfterDel.IsStrictlyIdentical);
                Assert.Equal(20, vSealsAfterDel.VerifiedIdenticalCount);

                var vManAfterDel = MirrorSafetyEngine.StartArchiveIntegrityFromManifest(plan, false)
                    .TaskHandle.GetAwaiter().GetResult();
                Assert.True(vManAfterDel.IsStrictlyIdentical);
                Assert.Equal(20, vManAfterDel.VerifiedIdenticalCount);

                // Altération d'1 octet dans l'archive après suppression source : détectée dans les 2 modes
                File.WriteAllBytes(archTarget, badBytes);
                var vSealsCorrupt = MirrorSafetyEngine.StartArchiveIntegrityFromSeals(copyRes.ArchivedFolderARoot, copyRes.CopiedSeals, false)
                    .TaskHandle.GetAwaiter().GetResult();
                Assert.False(vSealsCorrupt.IsStrictlyIdentical);
                Assert.Equal(1, vSealsCorrupt.HashMismatchCount);

                var vManCorrupt = MirrorSafetyEngine.StartArchiveIntegrityFromManifest(plan, false)
                    .TaskHandle.GetAwaiter().GetResult();
                Assert.False(vManCorrupt.IsStrictlyIdentical);
                Assert.Equal(1, vManCorrupt.HashMismatchCount);
            }
            finally
            {
                try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true); } catch { }
            }
        }

        [Fact]
        public void AnalyzeAndExportLongPathsBeforeArchive_DetectsDestinationOverflow_GeneratesCsvHtml_AndFiltersCriticalFiles()
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "tg_lpf_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            string srcRoot = Path.Combine(tempRoot, "Compta");
            string deepSub = Path.Combine(
                srcRoot,
                "SousDossier_Tres_Long_Numero_Un_Pour_Test_Archivage",
                "Deuxieme_Niveau_Imbrique_Avec_Nom_Metier_Detaille");
            string destParent = Path.Combine(
                tempRoot,
                "Destination_Temporaire_Archivage_Entreprise_Long_Chemin_Pour_Depasser_255_Caracteres");
            try
            {
                Directory.CreateDirectory(deepSub);
                Directory.CreateDirectory(destParent);

                string shortFile = Path.Combine(srcRoot, "ok.txt");
                string longTargetFile = Path.Combine(deepSub, "rapport_financier_consolide_2020_version_finale.pdf");
                File.WriteAllText(shortFile, "SHORT_OK");
                File.WriteAllText(longTargetFile, "LONG_OVERFLOW_AT_DEST");
                File.SetLastWriteTime(shortFile, DateTime.Now.AddYears(-3));
                File.SetLastWriteTime(longTargetFile, DateTime.Now.AddYears(-3));

                // Le chemin source reste < 255 car., mais la destination projetée dépasse 255 car. !
                Assert.True(longTargetFile.Length < 255);

                var sc = new Scanner();
                using var cts = new System.Threading.CancellationTokenSource();
                var sr = sc.StartScanAsync(srcRoot, cts.Token).GetAwaiter().GetResult();
                sr.Root.FinalizeTree();

                var prev = MirrorSafetyEngine.BuildGuidedArchivePreview(sr.Root, 24, false, true, false);
                Assert.Equal(2, prev.ArchiveFilesCount);

                var analysis = MirrorSafetyEngine.AnalyzeLongPathsBeforeArchive(prev, destParent, new DateTime(2026, 11, 29, 18, 45, 0), false);
                Assert.True(analysis.HasAnyRisk);
                Assert.Equal(1, analysis.CriticalCount);
                Assert.Equal(1, analysis.ImpactedFoldersCount);
                Assert.True(analysis.MaxProjectedLength > 255);
                Assert.True(analysis.DestShorteningPotentialChars > 20);
                Assert.Contains(longTargetFile, analysis.CriticalSourcePathSet);
                var topDir = analysis.ImpactedFolders[0];
                Assert.Equal(deepSub.Length, topDir.SourceFolderLength);
                Assert.Equal(Path.GetFileName(longTargetFile), topDir.LongestFileName);
                Assert.Equal(topDir.SourceFolderLength + 1 + topDir.LongestFileNameLength, topDir.MaxSourceFileLength);
                Assert.Equal(topDir.MaxSourceFileLength + topDir.ArchivePrefixDelta, topDir.MaxProjectedTargetLength);

                // Génération des fichiers CSV + HTML (soumis à la DLP)
                MirrorSafetyEngine.ExportLongPathPreFlightReport(analysis, false);
                Assert.True(File.Exists(analysis.CsvPath));
                Assert.True(File.Exists(analysis.HtmlPath));

                string csv = File.ReadAllText(analysis.CsvPath);
                string html = File.ReadAllText(analysis.HtmlPath);
                Assert.Contains("rapport_financier_consolide_2020_version_finale.pdf", csv);
                Assert.Contains("CRITIQUE (> 255)", csv);
                Assert.Contains("Content-Security-Policy", html);
                Assert.Contains("rapport_financier_consolide_2020_version_finale.pdf", html);

                // DLP bloque l'export vers OneDrive
                var blockedAnalysis = MirrorSafetyEngine.AnalyzeLongPathsBeforeArchive(prev, @"C:\Users\Test\OneDrive\Archives", DateTime.Now, false);
                Assert.Throws<InvalidOperationException>(() => MirrorSafetyEngine.ExportLongPathPreFlightReport(blockedAnalysis, false));

                // Action « Exclure les > 255 car. et copier le reste »
                var filtered = MirrorSafetyEngine.FilterOutPathsFromPreview(prev, analysis.CriticalSourcePathSet);
                Assert.Equal(1, filtered.ArchiveFilesCount);
                Assert.Single(filtered.EligibleFilePaths);
                Assert.Equal(shortFile, filtered.EligibleFilePaths[0], ignoreCase: true);
            }
            finally
            {
                try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true); } catch { }
            }
        }
    }
}
