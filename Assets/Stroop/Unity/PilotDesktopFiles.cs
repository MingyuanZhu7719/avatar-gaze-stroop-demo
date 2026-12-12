#if STROOP_XR_PREVIEW
using System;
using AvatarStroop.Runtime;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
#endif

namespace AvatarStroop.Unity
{
    internal static class PilotDesktopFiles
    {
        public static string BrowseClip()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            string path;
            try { path = ChooseRecording(); }
            catch (Exception error) when (!Fatal(error))
            {
                throw new InvalidOperationException("Windows could not open the file picker. Paste the assigned .yoked.csv path instead.");
            }
            if (path == null) return null;
            if (!path.EndsWith(".yoked.csv", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
                throw new InvalidOperationException("Select one existing .yoked.csv recording.");
            return path;
#else
            throw new PlatformNotSupportedException("File browsing requires the Windows player. Paste the assigned .yoked.csv path instead.");
#endif
        }

        public static void OpenCsv(PilotSessionRecorder recorder)
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            if (recorder == null || !recorder.Completed || recorder.Failure != null)
                throw new InvalidOperationException("Open CSV requires a session file that closed without a recording error.");
            string path = recorder.FilePath;
            if (!ViveCsvPathPolicy.FitsExistingFile(path))
                throw new InvalidOperationException(ViveCsvPathPolicy.OpenNotice);

            bool launching = false;
            try
            {
                if (!String.Equals(Path.GetExtension(path), ".csv", StringComparison.OrdinalIgnoreCase))
                    throw new IOException();
                // Reuse drive, reparse-point and final-handle path checks. Keep
                // the read handle open through the handoff to the default app.
                using (var file = ViveSessionEvidenceController.OpenLocalReadOnly(path))
                {
                    foreach (char expected in PilotSessionRecorder.Header + "\n")
                        if (file.ReadByte() != expected) throw new IOException();
                    launching = true;
                    using (Process.Start(new ProcessStartInfo(path) {
                        UseShellExecute = true, Verb = "open", WorkingDirectory = Path.GetDirectoryName(path)
                    })) { }
                }
            }
            catch (Exception error) when (!Fatal(error))
            {
                throw new InvalidOperationException(launching
                    ? "Windows could not open the CSV. Check the default app for .csv files and retry."
                    : "The session CSV could not be verified. Check that it is still in its original local folder.");
            }
#else
            throw new PlatformNotSupportedException("Open CSV requires the Windows player.");
#endif
        }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        static bool Fatal(Exception error)
        {
            return error is OutOfMemoryException || error is StackOverflowException || error is AccessViolationException;
        }

        const uint HideReadOnly = 0x4, NoChangeDir = 0x8, PathMustExist = 0x800, FileMustExist = 0x1000,
            Explorer = 0x80000, DontAddToRecent = 0x02000000;

        // OPENFILENAMEW. Use pointers for the double-NUL filter and writable
        // filename buffer so Mono does not truncate embedded NULs on marshalling.
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct OpenFileName
        {
            public int Size;
            public IntPtr Owner, Instance, Filter, CustomFilter;
            public int CustomFilterLength, FilterIndex;
            public IntPtr File;
            public int FileCapacity;
            public IntPtr FileTitle;
            public int FileTitleCapacity;
            public IntPtr InitialDirectory;
            public string Title;
            public uint Flags;
            public ushort FileOffset, ExtensionOffset;
            public IntPtr DefaultExtension, CustomData, Hook, TemplateName, Reserved;
            public uint ReservedFlags, ExtendedFlags;
        }

        [DllImport("user32.dll", ExactSpelling = true)]
        static extern IntPtr GetActiveWindow();
        [DllImport("comdlg32.dll", ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool GetOpenFileNameW(ref OpenFileName dialog);
        [DllImport("comdlg32.dll", ExactSpelling = true)]
        static extern uint CommDlgExtendedError();

        static string ChooseRecording()
        {
            var dialog = new OpenFileName {
                Size = Marshal.SizeOf(typeof(OpenFileName)), Owner = GetActiveWindow(),
                FilterIndex = 1, FileCapacity = 32768, Title = "Select the assigned Yoked recording",
                Flags = Explorer | NoChangeDir | HideReadOnly | FileMustExist | PathMustExist | DontAddToRecent
            };
            try
            {
                dialog.Filter = Marshal.StringToHGlobalUni("Yoked recordings (*.yoked.csv)\0*.yoked.csv\0");
                dialog.File = Marshal.AllocHGlobal(dialog.FileCapacity * sizeof(char));
                Marshal.WriteInt16(dialog.File, 0);
                if (GetOpenFileNameW(ref dialog)) return Marshal.PtrToStringUni(dialog.File);
                if (CommDlgExtendedError() == 0) return null;
                throw new IOException();
            }
            finally
            {
                Marshal.FreeHGlobal(dialog.File);
                Marshal.FreeHGlobal(dialog.Filter);
            }
        }
#endif
    }
}
#endif
