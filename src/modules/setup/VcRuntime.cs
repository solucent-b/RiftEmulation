using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace RiftEmulation.Setup
{
    /// <summary>
    /// Dolphin, Azahar and Lichii are built with Microsoft Visual C++ and need its runtime (2015-2022, x64).
    /// It is often present; on a clean PC it may not be. Microsoft's installer needs administrator rights,
    /// so Windows shows its own permission prompt when it runs.
    /// </summary>
    internal static class VcRuntime
    {
        public static bool IsPresent(int minMinor)
        {
            try
            {
                using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                using var k = hklm.OpenSubKey(@"SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64");
                if (k != null && Convert.ToInt32(k.GetValue("Installed", 0)) == 1)
                {
                    int major = Convert.ToInt32(k.GetValue("Major", 0));
                    int minor = Convert.ToInt32(k.GetValue("Minor", 0));
                    if (major > 14 || (major == 14 && minor >= minMinor)) return true;
                }
            }
            catch { }
            try
            {
                string sys = Environment.GetFolderPath(Environment.SpecialFolder.System);
                foreach (var dll in new[] { "msvcp140.dll", "vcruntime140.dll", "vcruntime140_1.dll" })
                {
                    var p = Path.Combine(sys, dll);
                    if (!File.Exists(p)) return false;
                    var v = FileVersionInfo.GetVersionInfo(p);
                    if (v.FileMajorPart < 14 || (v.FileMajorPart == 14 && v.FileMinorPart < minMinor)) return false;
                }
                return true;
            }
            catch { return false; }
        }

        /// <summary>Downloads Microsoft's redistributable, checks its signature, runs it. True when the runtime is then present.</summary>
        public static async Task<bool> InstallAsync(string url, string downloadDir, int minMinor, CancellationToken ct)
        {
            Directory.CreateDirectory(downloadDir);
            string exe = Path.Combine(downloadDir, "vc_redist.x64.exe");
            await Net.DownloadAsync(url, exe, 0, null, null, ct).ConfigureAwait(false);
            if (!IsSignedByMicrosoft(exe))
            {
                Net.TryDelete(exe);
                throw new SetupException("The Microsoft Visual C++ runtime download wasn't signed by Microsoft, so it wasn't run.");
            }
            try
            {
                var psi = new ProcessStartInfo(exe, "/install /passive /norestart") { UseShellExecute = true, Verb = "runas" };
                using var p = Process.Start(psi);
                if (p == null) return false;
                await p.WaitForExitAsync(ct).ConfigureAwait(false);
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return false; } // permission prompt declined
            finally { try { Directory.Delete(downloadDir, true); } catch { } }
            return IsPresent(minMinor);
        }

        // ---- Authenticode check (WinVerifyTrust) ----
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WINTRUST_FILE_INFO
        {
            public uint cbStruct;
            public string pcwszFilePath;
            public IntPtr hFile;
            public IntPtr pgKnownSubject;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WINTRUST_DATA
        {
            public uint cbStruct;
            public IntPtr pPolicyCallbackData;
            public IntPtr pSIPClientData;
            public uint dwUIChoice;
            public uint fdwRevocationChecks;
            public uint dwUnionChoice;
            public IntPtr pFile;
            public uint dwStateAction;
            public IntPtr hWVTStateData;
            public IntPtr pwszURLReference;
            public uint dwProvFlags;
            public uint dwUIContext;
            public IntPtr pSignatureSettings;
        }

        [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false)]
        private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, ref WINTRUST_DATA data);

        internal static bool IsSignedByMicrosoft(string path)
        {
            var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
            var fileInfo = new WINTRUST_FILE_INFO { cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(), pcwszFilePath = path };
            IntPtr pFile = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
            try
            {
                Marshal.StructureToPtr(fileInfo, pFile, false);
                var data = new WINTRUST_DATA
                {
                    cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                    dwUIChoice = 2,            // WTD_UI_NONE
                    fdwRevocationChecks = 0,   // WTD_REVOKE_NONE
                    dwUnionChoice = 1,         // WTD_CHOICE_FILE
                    pFile = pFile,
                    dwProvFlags = 0x1000,      // WTD_CACHE_ONLY_URL_RETRIEVAL
                };
                if (WinVerifyTrust(IntPtr.Zero, ref action, ref data) != 0) return false;
#pragma warning disable SYSLIB0057
                var cert = X509Certificate.CreateFromSignedFile(path);
#pragma warning restore SYSLIB0057
                return cert.Subject.Contains("O=Microsoft Corporation", StringComparison.Ordinal);
            }
            catch { return false; }
            finally
            {
                Marshal.DestroyStructure<WINTRUST_FILE_INFO>(pFile);
                Marshal.FreeHGlobal(pFile);
            }
        }
    }
}
