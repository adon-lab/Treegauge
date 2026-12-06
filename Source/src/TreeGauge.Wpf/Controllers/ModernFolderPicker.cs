using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace TreeGaugeWpf
{
    /// <summary>
    /// Sélecteur natif de dossier Explorateur Windows (COM IFileOpenDialog + FOS_PICKFOLDERS).
    /// 100 % compatible C# 5 (.NET Framework 4.8 / PS1 et .NET 8 WPF), zéro dépendance externe,
    /// thème sombre/clair Windows 11 natif, Accès rapide, Ce PC, lecteurs cloud/réseau et Nouveau dossier.
    /// </summary>
    internal static class ModernFolderPicker
    {
        private const uint FOS_NOCHANGEDIR = 0x00000008;
        private const uint FOS_PICKFOLDERS = 0x00000020;
        private const uint FOS_FORCEFILESYSTEM = 0x00000040;
        private const uint FOS_PATHMUSTEXIST = 0x00000800;
        private const uint SIGDN_FILESYSPATH = 0x80058000;
        private const int ERROR_CANCELLED = unchecked((int)0x800704C7);

        [ComImport]
        [Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
        [ClassInterface(ClassInterfaceType.None)]
        private class FileOpenDialogRcw
        {
        }

        [ComImport]
        [Guid("42f85136-db7e-439c-85f1-e4075d135fc8")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileDialog
        {
            [PreserveSig] int Show(IntPtr parent);
            void SetFileTypes(uint cFileTypes, IntPtr rgFilterSpec);
            void SetFileTypeIndex(uint iFileType);
            void GetFileTypeIndex(out uint piFileType);
            void Advise(IntPtr pfde, out uint pdwCookie);
            void Unadvise(uint dwCookie);
            void SetOptions(uint fos);
            void GetOptions(out uint pfos);
            void SetDefaultFolder(IShellItem psi);
            void SetFolder(IShellItem psi);
            void GetFolder(out IShellItem ppsi);
            void GetCurrentSelection(out IShellItem ppsi);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string pszName);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
            void GetResult(out IShellItem ppsi);
            void AddPlace(IShellItem psi, int fdap);
            void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string pszDefaultExtension);
            void Close(int hr);
            void SetClientGuid(ref Guid guid);
            void ClearClientData();
            void SetFilter(IntPtr pFilter);
        }

        [ComImport]
        [Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem
        {
            void BindToHandler(IntPtr pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid bhid, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IntPtr ppv);
            void GetParent(out IShellItem ppsi);
            void GetDisplayName(uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
            void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
            void Compare(IShellItem psi, uint hint, out int piOrder);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
        private static extern int SHCreateItemFromParsingName(
            [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
            IntPtr pbc,
            ref Guid riid,
            [MarshalAs(UnmanagedType.Interface)] out IShellItem ppv);

        internal static string ShowDialog(Window owner, string title, string initialPath)
        {
            IFileDialog dialog = null;
            IShellItem initialItem = null;
            IShellItem resultItem = null;
            try
            {
                dialog = (IFileDialog)new FileOpenDialogRcw();

                uint options;
                dialog.GetOptions(out options);
                options |= FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM | FOS_PATHMUSTEXIST | FOS_NOCHANGEDIR;
                dialog.SetOptions(options);

                string cleanTitle = string.IsNullOrWhiteSpace(title) ? "Sélectionner un dossier" : title;
                dialog.SetTitle(cleanTitle);

                if (!string.IsNullOrWhiteSpace(initialPath))
                {
                    string dir = initialPath.Trim();
                    try
                    {
                        if (Directory.Exists(dir))
                        {
                            Guid shellItemIid = new Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe");
                            if (SHCreateItemFromParsingName(dir, IntPtr.Zero, ref shellItemIid, out initialItem) == 0 && initialItem != null)
                            {
                                dialog.SetFolder(initialItem);
                            }
                        }
                    }
                    catch { }
                }

                IntPtr hwnd = IntPtr.Zero;
                if (owner != null)
                {
                    try { hwnd = new WindowInteropHelper(owner).Handle; } catch { }
                }

                int hr = dialog.Show(hwnd);
                if (hr == ERROR_CANCELLED) return null;
                if (hr != 0) Marshal.ThrowExceptionForHR(hr);

                dialog.GetResult(out resultItem);
                if (resultItem == null) return null;

                string selectedPath;
                resultItem.GetDisplayName(SIGDN_FILESYSPATH, out selectedPath);
                return string.IsNullOrWhiteSpace(selectedPath) ? null : selectedPath;
            }
            catch
            {
                // Repli sécurisé vers FolderBrowserDialog uniquement si COM IFileDialog échoue
                try
                {
                    using (var fbd = new System.Windows.Forms.FolderBrowserDialog())
                    {
                        fbd.ShowNewFolderButton = true;
                        if (!string.IsNullOrWhiteSpace(title)) fbd.Description = title;
                        if (!string.IsNullOrWhiteSpace(initialPath) && Directory.Exists(initialPath)) fbd.SelectedPath = initialPath;
                        if (fbd.ShowDialog() == System.Windows.Forms.DialogResult.OK && !string.IsNullOrWhiteSpace(fbd.SelectedPath))
                            return fbd.SelectedPath;
                    }
                }
                catch { }
                return null;
            }
            finally
            {
                if (resultItem != null) try { Marshal.ReleaseComObject(resultItem); } catch { }
                if (initialItem != null) try { Marshal.ReleaseComObject(initialItem); } catch { }
                if (dialog != null) try { Marshal.ReleaseComObject(dialog); } catch { }
            }
        }
    }
}
