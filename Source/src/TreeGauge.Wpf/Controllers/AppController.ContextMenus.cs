using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using TreeGaugeCore;

namespace TreeGaugeWpf
{
    internal partial class AppController
    {
        internal void InvokeCopyPathToClipboard(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            try { Clipboard.SetText(path); SetStatus("Chemin copié : " + path); } catch { }
        }

        internal void InvokeDeleteFolderNodeToRecycleBin(FolderNode folderNode)
        {
            if (folderNode == null || string.IsNullOrWhiteSpace(folderNode.FullPath) || folderNode.IsVirtualFilesNode) return;
            if (!Directory.Exists(folderNode.FullPath)) { MessageBox.Show("Dossier introuvable :\n" + folderNode.FullPath, "TreeGauge", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
            var conf = ConfirmTreeGaugeDeletion(new string[] { folderNode.FullPath }, folderNode.FullPath + "\n(" + FormatSize(folderNode.RawSize) + ")", "Arborescence");
            if (!conf.Confirmed) return;
            string delErr;
            if (!SafeDeleteToRecycleBin(folderNode.FullPath, true, out delErr))
            {
                WriteDeleteAuditEntry(folderNode.FullPath, folderNode.RawSize, true, conf.HasNetwork ? "SuppressionDefinitiveReseau" : "Corbeille", "Arborescence", "ERREUR: " + (delErr ?? ""));
                MessageBox.Show("Suppression bloquée ou échouée :\n" + delErr, "TreeGauge", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            WriteDeleteAuditEntry(folderNode.FullPath, folderNode.RawSize, true, conf.HasNetwork ? "SuppressionDefinitiveReseau" : "Corbeille", "Arborescence", "OK");
            FolderNode parent = folderNode.Parent;
            if (parent != null)
            {
                parent.SubFolders.Remove(folderNode);
                parent.AddSizeBubbleUp(-folderNode.RawSize, -folderNode.AllocatedSize, -folderNode.TotalFilesCount, -(folderNode.TotalFoldersCount + 1));
                parent.SyncToUi();
                SelectFolderNode(parent, false, true, true);
            }
            else { _rootNodes.Remove(folderNode); }
            InvalidateAnalysisCaches();
            SetStatus("Dossier supprimé : " + folderNode.FullPath);
        }

        internal void InvokeDeleteDetailItemToRecycleBin(DetailRowItem det)
        {
            if (det == null || string.IsNullOrWhiteSpace(det.FullPath)) return;
            if (det.IsDir && det.Node != null) { InvokeDeleteFolderNodeToRecycleBin(det.Node); return; }
            if (!File.Exists(det.FullPath)) return;
            var conf = ConfirmTreeGaugeDeletion(new string[] { det.FullPath }, det.FullPath + "\n(" + det.SizeStr + ")", "Détails");
            if (!conf.Confirmed) return;
            string delErr;
            if (!SafeDeleteToRecycleBin(det.FullPath, false, out delErr))
            {
                WriteDeleteAuditEntry(det.FullPath, det.RawSize, false, conf.HasNetwork ? "SuppressionDefinitiveReseau" : "Corbeille", "Détails", "ERREUR: " + (delErr ?? ""));
                MessageBox.Show("Suppression bloquée ou échouée :\n" + delErr, "TreeGauge", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            WriteDeleteAuditEntry(det.FullPath, det.RawSize, false, conf.HasNetwork ? "SuppressionDefinitiveReseau" : "Corbeille", "Détails", "OK");
            if (_activeNode != null) ArchiveActionEngine.RemovePathsFromTree(GetRootOfNode(_activeNode), new HashSet<string>(StringComparer.OrdinalIgnoreCase) { det.FullPath });
            InvalidateAnalysisCaches();
            if (_activeNode != null) { UpdateSummaryBar(_activeNode); UpdateActiveTab(); }
            SetStatus("Fichier supprimé : " + det.FullPath);
        }

        internal static bool IsDataRowDoubleClick(MouseButtonEventArgs e)
        {
            if (e == null || e.ChangedButton != MouseButton.Left) return false;
            var dep = e.OriginalSource as DependencyObject;
            if (dep == null) return false;
            if (FindVisualAncestor<CheckBox>(dep) != null) return false;
            return WpfVisualHelper.FindDataGridRowFromHit(dep) != null;
        }

        private void WireRightClickSelection(string gridName)
        {
            var dg = Ctrl<DataGrid>(gridName);
            if (dg == null) return;
            dg.PreviewMouseRightButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                var row = WpfVisualHelper.FindDataGridRowFromHit(e.OriginalSource as DependencyObject);
                if (row != null && row.Item != null) dg.SelectedItem = row.Item;
            };
        }

        internal void WireContextMenusAndShortcuts()
        {
            // Right-click row selection across all grids
            foreach (string g in new string[] { "TreemapFilesGrid","DetailsGrid","ExtFilesGrid","AgeFilesGrid","Top100Grid","AnomaliesGrid","DuplicatesGrid","GlobalSearchGrid","OwnerFilesGrid","ArchRecGrid","ArchFilesGrid","DiffFilesGrid" })
                WireRightClickSelection(g);

            // TreeView right-click
            var tree = Ctrl<TreeView>("FolderTree");
            if (tree != null) tree.PreviewMouseRightButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                var tvi = FindVisualAncestor<TreeViewItem>(e.OriginalSource as DependencyObject);
                if (tvi != null) tvi.IsSelected = true;
            };

            WireMenu("CtxTreeOpenExplorer", delegate { var n = tree != null ? tree.SelectedItem as FolderNode : null; if (n != null) ShellHelper.OpenInExplorer(n.FullPath, true); });
            WireMenu("CtxTreeCopyPath", delegate { var n = tree != null ? tree.SelectedItem as FolderNode : null; if (n != null) InvokeCopyPathToClipboard(n.FullPath); });
            WireMenu("CtxTreeSubScan", delegate { var n = tree != null ? tree.SelectedItem as FolderNode : null; if (n != null && !n.IsVirtualFilesNode) StartScan(n.FullPath); });
            WireMenu("CtxTreeRescan", delegate { var n = tree != null ? tree.SelectedItem as FolderNode : null; if (n != null && !n.IsVirtualFilesNode) StartScan(n.FullPath); });
            WireMenu("CtxTreeArchiveFolder", delegate { var n = tree != null ? tree.SelectedItem as FolderNode : null; if (n != null && !n.IsVirtualFilesNode) InvokeArchiveFullFolder(n.FullPath); });
            WireMenu("CtxTreeExclude", delegate { var n = tree != null ? tree.SelectedItem as FolderNode : null; if (n != null && !string.IsNullOrWhiteSpace(n.Name)) AddExclusionTokens(new string[] { n.Name }); });
            WireMenu("CtxTreeRecycleBin", delegate { var n = tree != null ? tree.SelectedItem as FolderNode : null; if (n != null) InvokeDeleteFolderNodeToRecycleBin(n); });

            // Treemap files context menu
            var tmG = Ctrl<DataGrid>("TreemapFilesGrid");
            WireMenu("CtxTmOpenFile", delegate { var it = tmG != null ? tmG.SelectedItem as SimpleFileDisplayRow : null; if (it != null) InvokeOpenFileSafe(it.FullPath); });
            WireMenu("CtxTmOpenExplorer", delegate { var it = tmG != null ? tmG.SelectedItem as SimpleFileDisplayRow : null; if (it != null) ShellHelper.OpenInExplorer(it.FullPath, false); });
            WireMenu("CtxTmCopyPath", delegate { var it = tmG != null ? tmG.SelectedItem as SimpleFileDisplayRow : null; if (it != null) InvokeCopyPathToClipboard(it.FullPath); });
            WireMenu("CtxTmArchiveItem", delegate
            {
                var it = tmG != null ? tmG.SelectedItem as SimpleFileDisplayRow : null;
                if (it == null || string.IsNullOrWhiteSpace(it.FullPath)) return;
                long sz = 0; try { if (File.Exists(it.FullPath)) sz = new FileInfo(it.FullPath).Length; } catch { }
                InvokeRunArchiveAction(new List<ArchiveFileItem> { new ArchiveFileItem { FullPath = it.FullPath, Name = it.Name, RawSize = sz } }, it.Name, "");
            });
            WireMenu("CtxTmRecycleBin", delegate
            {
                var it = tmG != null ? tmG.SelectedItem as SimpleFileDisplayRow : null;
                if (it == null || string.IsNullOrWhiteSpace(it.FullPath)) return;
                long sz = 0; try { if (File.Exists(it.FullPath)) sz = new FileInfo(it.FullPath).Length; } catch { }
                InvokeDeleteDetailItemToRecycleBin(new DetailRowItem { FullPath = it.FullPath, Name = it.Name, SizeStr = it.SizeStr, RawSize = sz, IsDir = false });
            });

            // Details context menu
            var detG = Ctrl<DataGrid>("DetailsGrid");
            WireMenu("CtxDetOpenFile", delegate { var it = detG != null ? detG.SelectedItem as DetailRowItem : null; if (it != null && !it.IsDir) InvokeOpenFileSafe(it.FullPath); });
            WireMenu("CtxDetOpenExplorer", delegate { var it = detG != null ? detG.SelectedItem as DetailRowItem : null; if (it != null) ShellHelper.OpenInExplorer(it.FullPath, it.IsDir); });
            WireMenu("CtxDetCopyPath", delegate { var it = detG != null ? detG.SelectedItem as DetailRowItem : null; if (it != null) InvokeCopyPathToClipboard(it.FullPath); });
            WireMenu("CtxDetSubScan", delegate { var it = detG != null ? detG.SelectedItem as DetailRowItem : null; if (it != null && it.IsDir && Directory.Exists(it.FullPath)) StartScan(it.FullPath); });
            WireMenu("CtxDetArchiveItem", delegate
            {
                var it = detG != null ? detG.SelectedItem as DetailRowItem : null;
                if (it == null) return;
                if (it.IsDir) InvokeArchiveFullFolder(it.FullPath);
                else InvokeRunArchiveAction(new List<ArchiveFileItem> { new ArchiveFileItem { FullPath = it.FullPath, Name = it.Name, RawSize = it.RawSize } }, it.Name, "");
            });
            WireMenu("CtxDetRecycleBin", delegate { var it = detG != null ? detG.SelectedItem as DetailRowItem : null; if (it != null) InvokeDeleteDetailItemToRecycleBin(it); });

            // Extensions files context menu (same actions as Details)
            var extFG = Ctrl<DataGrid>("ExtFilesGrid");
            WireMenu("CtxExtOpenFile", delegate { var it = extFG != null ? extFG.SelectedItem as DetailRowItem : null; if (it != null) InvokeOpenFileSafe(it.FullPath); });
            WireMenu("CtxExtOpenExplorer", delegate { var it = extFG != null ? extFG.SelectedItem as DetailRowItem : null; if (it != null) ShellHelper.OpenInExplorer(it.FullPath, false); });
            WireMenu("CtxExtCopyPath", delegate { var it = extFG != null ? extFG.SelectedItem as DetailRowItem : null; if (it != null) InvokeCopyPathToClipboard(it.FullPath); });
            WireMenu("CtxExtArchiveItem", delegate
            {
                var it = extFG != null ? extFG.SelectedItem as DetailRowItem : null;
                if (it != null) InvokeRunArchiveAction(new List<ArchiveFileItem> { new ArchiveFileItem { FullPath = it.FullPath, Name = it.Name, RawSize = it.RawSize } }, it.Name, "");
            });
            WireMenu("CtxExtRecycleBin", delegate
            {
                var it = extFG != null ? extFG.SelectedItem as DetailRowItem : null;
                if (it != null) InvokeDeleteDetailRowsList(new List<DetailRowItem> { it }, "Extensions", delegate { if (_activeNode != null) RenderExtensionsTab(_activeNode); });
            });

            // Age files context menu (same actions as Details)
            var ageFG = Ctrl<DataGrid>("AgeFilesGrid");
            WireMenu("CtxAgeOpenFile", delegate { var it = ageFG != null ? ageFG.SelectedItem as DetailRowItem : null; if (it != null) InvokeOpenFileSafe(it.FullPath); });
            WireMenu("CtxAgeOpenExplorer", delegate { var it = ageFG != null ? ageFG.SelectedItem as DetailRowItem : null; if (it != null) ShellHelper.OpenInExplorer(it.FullPath, false); });
            WireMenu("CtxAgeCopyPath", delegate { var it = ageFG != null ? ageFG.SelectedItem as DetailRowItem : null; if (it != null) InvokeCopyPathToClipboard(it.FullPath); });
            WireMenu("CtxAgeArchiveItem", delegate
            {
                var it = ageFG != null ? ageFG.SelectedItem as DetailRowItem : null;
                if (it != null) InvokeRunArchiveAction(new List<ArchiveFileItem> { new ArchiveFileItem { FullPath = it.FullPath, Name = it.Name, RawSize = it.RawSize } }, it.Name, "");
            });
            WireMenu("CtxAgeRecycleBin", delegate
            {
                var it = ageFG != null ? ageFG.SelectedItem as DetailRowItem : null;
                if (it != null) InvokeDeleteDetailRowsList(new List<DetailRowItem> { it }, "Âge des fichiers", delegate { if (_activeNode != null) RenderAgeTab(_activeNode); });
            });

            // Top100 context menu
            var t100G = Ctrl<DataGrid>("Top100Grid");
            WireMenu("CtxTopOpenFile", delegate { var it = t100G != null ? t100G.SelectedItem as Top100RowItem : null; if (it != null) InvokeOpenFileSafe(it.FullPath); });
            WireMenu("CtxTopOpenExplorer", delegate { var it = t100G != null ? t100G.SelectedItem as Top100RowItem : null; if (it != null) ShellHelper.OpenInExplorer(it.FullPath, false); });
            WireMenu("CtxTopCopyPath", delegate { var it = t100G != null ? t100G.SelectedItem as Top100RowItem : null; if (it != null) InvokeCopyPathToClipboard(it.FullPath); });
            WireMenu("CtxTopArchiveItem", delegate { var it = t100G != null ? t100G.SelectedItem as Top100RowItem : null; if (it != null) InvokeRunArchiveAction(new List<ArchiveFileItem> { new ArchiveFileItem { FullPath = it.FullPath, Name = it.Name, RawSize = it.RawSize } }, it.Name, ""); });
            WireMenu("CtxTopRecycleBin", delegate { var it = t100G != null ? t100G.SelectedItem as Top100RowItem : null; if (it != null) InvokeSendTop100ToRecycleBin(new List<Top100RowItem> { it }); });

            // Anomalies context menu
            var anG = Ctrl<DataGrid>("AnomaliesGrid");
            WireMenu("CtxAnomOpenFile", delegate { var it = anG != null ? anG.SelectedItem as AnomalyItem : null; if (it != null && !it.IsDir) InvokeOpenFileSafe(it.FullPath); });
            WireMenu("CtxAnomOpenExplorer", delegate { var it = anG != null ? anG.SelectedItem as AnomalyItem : null; if (it != null) ShellHelper.OpenInExplorer(it.FullPath, it.IsDir); });
            WireMenu("CtxAnomCopyPath", delegate { var it = anG != null ? anG.SelectedItem as AnomalyItem : null; if (it != null) InvokeCopyPathToClipboard(it.FullPath); });
            WireMenu("CtxAnomArchiveItem", delegate
            {
                var it = anG != null ? anG.SelectedItem as AnomalyItem : null;
                if (it == null) return;
                if (it.IsDir) InvokeArchiveFullFolder(it.FullPath);
                else InvokeRunArchiveAction(new List<ArchiveFileItem> { new ArchiveFileItem { FullPath = it.FullPath, Name = it.Name, RawSize = it.RawSize } }, it.Name, "");
            });
            WireMenu("CtxAnomRecycleBin", delegate { var it = anG != null ? anG.SelectedItem as AnomalyItem : null; if (it != null) InvokeSendAnomaliesToRecycleBin(new List<AnomalyItem> { it }); });

            // Duplicates context menu
            var dupG = Ctrl<DataGrid>("DuplicatesGrid");
            WireMenu("CtxDupOpenFile", delegate { var r = dupG != null ? dupG.SelectedItem as DuplicateDisplayRow : null; if (r != null && !r.IsGroupHeader) InvokeOpenFileSafe(r.FullPath); });
            WireMenu("CtxDupOpenExplorer", delegate { var r = dupG != null ? dupG.SelectedItem as DuplicateDisplayRow : null; if (r != null && !r.IsGroupHeader) ShellHelper.OpenInExplorer(r.FullPath, false); });
            WireMenu("CtxDupCopyPath", delegate { var r = dupG != null ? dupG.SelectedItem as DuplicateDisplayRow : null; if (r != null && !r.IsGroupHeader) InvokeCopyPathToClipboard(r.FullPath); });
            WireMenu("CtxDupArchiveItem", delegate { var r = dupG != null ? dupG.SelectedItem as DuplicateDisplayRow : null; if (r != null && !r.IsGroupHeader) InvokeRunArchiveAction(new List<ArchiveFileItem> { new ArchiveFileItem { FullPath = r.FullPath, Name = r.Name, RawSize = r.Size } }, r.Name, ""); });
            WireMenu("CtxDupDelete", delegate
            {
                var r = dupG != null ? dupG.SelectedItem as DuplicateDisplayRow : null;
                if (r == null || r.IsGroupHeader || !File.Exists(r.FullPath)) return;
                var conf = ConfirmTreeGaugeDeletion(new string[] { r.FullPath }, r.FullPath + "\n(" + r.SizeStr + ")", "Doublons");
                if (!conf.Confirmed) return;
                string delErr;
                if (!SafeDeleteToRecycleBin(r.FullPath, false, out delErr))
                {
                    WriteDeleteAuditEntry(r.FullPath, r.Size, false, conf.HasNetwork ? "SuppressionDefinitiveReseau" : "Corbeille", "Doublons", "ERREUR: " + (delErr ?? ""));
                    MessageBox.Show("Suppression bloquée ou échouée :\n" + delErr, "TreeGauge", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
                WriteDeleteAuditEntry(r.FullPath, r.Size, false, conf.HasNetwork ? "SuppressionDefinitiveReseau" : "Corbeille", "Doublons", "OK");
                RemoveDupPathsFromMemory(new HashSet<string>(StringComparer.OrdinalIgnoreCase) { r.FullPath });
            });

            // Global Search context menu
            var gsG = Ctrl<DataGrid>("GlobalSearchGrid");
            WireMenu("CtxGsOpenFile", delegate { var it = gsG != null ? gsG.SelectedItem as GlobalSearchRow : null; if (it != null && !it.IsDir) InvokeOpenFileSafe(it.FullPath); });
            WireMenu("CtxGsGoToFolder", delegate { var it = gsG != null ? gsG.SelectedItem as GlobalSearchRow : null; if (it != null) { var t = (it.IsDir && it.Node != null) ? it.Node : it.ContainingFolder; if (t != null) { SelectFolderNode(t, true, true, true); HideGlobalSearchPanel(); } } });
            WireMenu("CtxGsOpenExplorer", delegate { var it = gsG != null ? gsG.SelectedItem as GlobalSearchRow : null; if (it != null) ShellHelper.OpenInExplorer(it.FullPath, it.IsDir); });
            WireMenu("CtxGsCopyPath", delegate { var it = gsG != null ? gsG.SelectedItem as GlobalSearchRow : null; if (it != null) InvokeCopyPathToClipboard(it.FullPath); });
            WireMenu("CtxGsArchiveItem", delegate
            {
                var it = gsG != null ? gsG.SelectedItem as GlobalSearchRow : null;
                if (it == null) return;
                if (it.IsDir) InvokeArchiveFullFolder(it.FullPath);
                else InvokeRunArchiveAction(new List<ArchiveFileItem> { new ArchiveFileItem { FullPath = it.FullPath, Name = it.Name, RawSize = it.RawSize } }, it.Name, "");
            });
            WireMenu("CtxGsRecycleBin", delegate
            {
                var it = gsG != null ? gsG.SelectedItem as GlobalSearchRow : null;
                if (it == null) return;
                if (it.IsDir && it.Node != null) { InvokeDeleteFolderNodeToRecycleBin(it.Node); InvokeGlobalSearch(); return; }
                InvokeDeleteDetailItemToRecycleBin(new DetailRowItem { FullPath = it.FullPath, IsDir = false, SizeStr = it.SizeStr, RawSize = it.RawSize, ContainingFolder = it.ContainingFolder });
                InvokeGlobalSearch();
            });

            // Owner files context menu
            var ownFG = Ctrl<DataGrid>("OwnerFilesGrid");
            WireMenu("CtxOwnOpenFile", delegate { var it = ownFG != null ? ownFG.SelectedItem as OwnerFileItem : null; if (it != null) InvokeOpenFileSafe(it.FullPath); });
            WireMenu("CtxOwnOpenExplorer", delegate { var it = ownFG != null ? ownFG.SelectedItem as OwnerFileItem : null; if (it != null) ShellHelper.OpenInExplorer(it.FullPath, false); });
            WireMenu("CtxOwnCopyPath", delegate { var it = ownFG != null ? ownFG.SelectedItem as OwnerFileItem : null; if (it != null) InvokeCopyPathToClipboard(it.FullPath); });
            WireMenu("CtxOwnArchiveItem", delegate { var it = ownFG != null ? ownFG.SelectedItem as OwnerFileItem : null; if (it != null) InvokeRunArchiveAction(new List<ArchiveFileItem> { new ArchiveFileItem { FullPath = it.FullPath, Name = it.Name, RawSize = it.RawSize } }, it.Name, ""); });
            WireMenu("CtxOwnRecycleBin", delegate { var it = ownFG != null ? ownFG.SelectedItem as OwnerFileItem : null; if (it != null) InvokeDeleteOwnerFiles(new List<OwnerFileItem> { it }); });

            // Diff files context menu
            var diffFG = Ctrl<DataGrid>("DiffFilesGrid");
            WireMenu("CtxDiffOpenFile", delegate { var it = diffFG != null ? diffFG.SelectedItem as DiffFileItem : null; if (it != null && !string.IsNullOrWhiteSpace(it.TargetPath)) InvokeOpenFileSafe(it.TargetPath); });
            WireMenu("CtxDiffOpenExplorer", delegate { var it = diffFG != null ? diffFG.SelectedItem as DiffFileItem : null; if (it != null && !string.IsNullOrWhiteSpace(it.TargetPath)) ShellHelper.OpenInExplorer(it.TargetPath, false); });
            WireMenu("CtxDiffCopyPath", delegate { var it = diffFG != null ? diffFG.SelectedItem as DiffFileItem : null; if (it != null && !string.IsNullOrWhiteSpace(it.TargetPath)) InvokeCopyPathToClipboard(it.TargetPath); });
            WireMenu("CtxDiffArchiveItem", delegate
            {
                var it = diffFG != null ? diffFG.SelectedItem as DiffFileItem : null;
                if (it == null || string.IsNullOrWhiteSpace(it.TargetPath) || !File.Exists(it.TargetPath)) return;
                long sz = 0; try { sz = new FileInfo(it.TargetPath).Length; } catch { }
                InvokeRunArchiveAction(new List<ArchiveFileItem> { new ArchiveFileItem { FullPath = it.TargetPath, Name = it.Name, RawSize = sz } }, it.Name, "");
            });
            WireMenu("CtxDiffRecycleBin", delegate
            {
                var it = diffFG != null ? diffFG.SelectedItem as DiffFileItem : null;
                if (it == null || string.IsNullOrWhiteSpace(it.TargetPath) || !File.Exists(it.TargetPath)) return;
                long sz = 0; try { sz = new FileInfo(it.TargetPath).Length; } catch { }
                InvokeDeleteDetailItemToRecycleBin(new DetailRowItem { FullPath = it.TargetPath, Name = it.Name, SizeStr = FormatSize(sz), RawSize = sz, IsDir = false });
            });

            // Archive Recommendations & Eligible Files context menus
            var recG = Ctrl<DataGrid>("ArchRecGrid");
            WireMenu("CtxArchRecFilterTarget", delegate { var it = recG != null ? recG.SelectedItem as ArchiveRecommendationItem : null; if (it != null) { _archTargetFilterKind = IsChecked("RbArchByExt") ? "Extension" : "Folder"; _archTargetFilterValue = it.Target; ApplyArchiveFileFilter(); } });
            WireMenu("CtxArchRecOpenExplorer", delegate { var it = recG != null ? recG.SelectedItem as ArchiveRecommendationItem : null; if (it != null && Directory.Exists(it.Target)) ShellHelper.OpenInExplorer(it.Target, true); });
            WireMenu("CtxArchRecCopyPath", delegate { var it = recG != null ? recG.SelectedItem as ArchiveRecommendationItem : null; if (it != null) InvokeCopyPathToClipboard(it.Target); });
            WireMenu("CtxArchRecArchiveTarget", delegate
            {
                var it = recG != null ? recG.SelectedItem as ArchiveRecommendationItem : null;
                if (it == null || _archReportResult == null) return;
                var list = ArchiveReportEngine.FilterByTarget(_archReportResult.EligibleFiles, IsChecked("RbArchByExt") ? "Extension" : "Folder", it.Target);
                InvokeRunArchiveAction(list, it.Target, "");
            });
            WireMenu("CtxArchRecArchiveFullFolder", delegate { var it = recG != null ? recG.SelectedItem as ArchiveRecommendationItem : null; if (it != null && Directory.Exists(it.Target)) InvokeArchiveFullFolder(it.Target); });

            var afG = Ctrl<DataGrid>("ArchFilesGrid");
            WireMenu("CtxArchFileOpenFile", delegate { var it = afG != null ? afG.SelectedItem as ArchiveFileItem : null; if (it != null) InvokeOpenFileSafe(it.FullPath); });
            WireMenu("CtxArchFileOpenExplorer", delegate { var it = afG != null ? afG.SelectedItem as ArchiveFileItem : null; if (it != null) ShellHelper.OpenInExplorer(it.FullPath, false); });
            WireMenu("CtxArchFileCopyPath", delegate { var it = afG != null ? afG.SelectedItem as ArchiveFileItem : null; if (it != null) InvokeCopyPathToClipboard(it.FullPath); });
            WireMenu("CtxArchFileArchiveOne", delegate { var it = afG != null ? afG.SelectedItem as ArchiveFileItem : null; if (it != null) InvokeRunArchiveAction(new List<ArchiveFileItem> { it }, it.Name, ""); });
            WireMenu("CtxArchFileRecycleBin", delegate { var it = afG != null ? afG.SelectedItem as ArchiveFileItem : null; if (it != null) InvokeDeleteArchiveFiles(new List<ArchiveFileItem> { it }); });

            // Global Keyboard Shortcuts
            MainWindow.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
                bool alt = (Keyboard.Modifiers & ModifierKeys.Alt) == ModifierKeys.Alt;
                if (e.Key == Key.F5)
                {
                    var cb = Ctrl<ComboBox>("TxtPath");
                    if (cb != null && !string.IsNullOrWhiteSpace(cb.Text)) { e.Handled = true; StartScan(cb.Text, true); }
                    return;
                }
                if (alt && e.Key == Key.Left) { e.Handled = true; NavigateHistoryBack(); return; }
                if (alt && e.Key == Key.Right) { e.Handled = true; NavigateHistoryForward(); return; }
            };

            // Mouse Back / Forward navigation buttons (XButton1 / XButton2) across all tabs
            MainWindow.PreviewMouseDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ChangedButton == MouseButton.XButton1) { e.Handled = true; NavigateHistoryBack(); }
                else if (e.ChangedButton == MouseButton.XButton2) { e.Handled = true; NavigateHistoryForward(); }
            };
        }

        private void WireMenu(string name, Action handler)
        {
            var mi = Ctrl<MenuItem>(name);
            if (mi != null) mi.Click += delegate { handler(); };
        }
    }
}
