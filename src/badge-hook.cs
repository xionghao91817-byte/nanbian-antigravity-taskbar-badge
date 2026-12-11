using System;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace AntigravityTaskbarBadgeHook
{
    internal static class NativeLaunch
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct STARTUPINFO
        {
            public int cb;
            public string lpReserved;
            public string lpDesktop;
            public string lpTitle;
            public int dwX;
            public int dwY;
            public int dwXSize;
            public int dwYSize;
            public int dwXCountChars;
            public int dwYCountChars;
            public int dwFillAttribute;
            public int dwFlags;
            public short wShowWindow;
            public short cbReserved2;
            public IntPtr lpReserved2;
            public IntPtr hStdInput;
            public IntPtr hStdOutput;
            public IntPtr hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PROCESS_INFORMATION
        {
            public IntPtr hProcess;
            public IntPtr hThread;
            public int dwProcessId;
            public int dwThreadId;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool CreateProcess(
            string lpApplicationName,
            StringBuilder lpCommandLine,
            IntPtr lpProcessAttributes,
            IntPtr lpThreadAttributes,
            bool bInheritHandles,
            uint dwCreationFlags,
            IntPtr lpEnvironment,
            string lpCurrentDirectory,
            ref STARTUPINFO lpStartupInfo,
            out PROCESS_INFORMATION lpProcessInformation);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CloseHandle(IntPtr hObject);

        public const uint DETACHED_PROCESS = 0x00000008;
        public const uint CREATE_NEW_PROCESS_GROUP = 0x00000200;
        public const uint CREATE_BREAKAWAY_FROM_JOB = 0x01000000;
        public const uint CREATE_NO_WINDOW = 0x08000000;

        public static bool SpawnDetached(string exePath, string arguments, string workingDir)
        {
            string cmdLineStr = "\"" + exePath + "\"" + (string.IsNullOrEmpty(arguments) ? "" : " " + arguments);
            uint baseFlags = CREATE_NO_WINDOW | DETACHED_PROCESS | CREATE_NEW_PROCESS_GROUP;
            if (TryCreate(exePath, cmdLineStr, workingDir, baseFlags | CREATE_BREAKAWAY_FROM_JOB))
                return true;
            return TryCreate(exePath, cmdLineStr, workingDir, baseFlags);
        }

        private static bool TryCreate(string exePath, string cmdLineStr, string workingDir, uint flags)
        {
            var si = new STARTUPINFO();
            si.cb = Marshal.SizeOf(typeof(STARTUPINFO));
            PROCESS_INFORMATION pi;
            var sb = new StringBuilder(cmdLineStr);
            bool ok = CreateProcess(exePath, sb, IntPtr.Zero, IntPtr.Zero, false, flags, IntPtr.Zero, workingDir, ref si, out pi);
            if (ok)
            {
                if (pi.hThread != IntPtr.Zero) CloseHandle(pi.hThread);
                if (pi.hProcess != IntPtr.Zero) CloseHandle(pi.hProcess);
            }
            return ok;
        }
    }

    internal static class Program
    {
        private const string PipeName = "AntigravityTaskbarBadge_v1";

        private static string ResolveConfigPath(string binDir)
        {
            string direct = Path.Combine(binDir, "config.json");
            if (File.Exists(direct)) return direct;
            var parent = Directory.GetParent(binDir.TrimEnd('\\', '/'));
            if (parent != null)
            {
                string parentCfg = Path.Combine(parent.FullName, "config.json");
                if (File.Exists(parentCfg)) return parentCfg;
            }
            return direct;
        }

        private static string ExtractJsonString(string json, string key)
        {
            if (string.IsNullOrEmpty(json)) return string.Empty;
            var m = Regex.Match(json, "\"" + key + "\"\\s*:\\s*\"((?:\\\\.|[^\"\\\\])*)\"", RegexOptions.CultureInvariant);
            return m.Success ? m.Groups[1].Value : string.Empty;
        }

        private static string ExtractJsonBool(string json, string key)
        {
            if (string.IsNullOrEmpty(json)) return string.Empty;
            var m = Regex.Match(json, "\"" + key + "\"\\s*:\\s*(true|false)\\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value.ToLowerInvariant() : string.Empty;
        }

        private static string EscapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "").Replace("\n", "");
        }

        private static string ReadStdinBounded(int timeoutMs)
        {
            if (!Console.IsInputRedirected) return string.Empty;
            string result = string.Empty;
            var done = new ManualResetEventSlim(false);
            var t = new Thread(() =>
            {
                try { result = Console.In.ReadToEnd(); }
                catch { }
                finally { done.Set(); }
            });
            t.IsBackground = true;
            t.Start();
            done.Wait(timeoutMs);
            return result ?? string.Empty;
        }

        private static bool IsDisabledOrIgnored(string configPath, string cmd, string terminationReason)
        {
            try
            {
                if (!File.Exists(configPath)) return false;
                string raw = File.ReadAllText(configPath, Encoding.UTF8);
                if (Regex.IsMatch(raw, "\"enabled\"\\s*:\\s*false\\b", RegexOptions.IgnoreCase))
                    return true;

                if (cmd == "stop" && !string.IsNullOrEmpty(terminationReason))
                {
                    var m = Regex.Match(raw, "\"ignore_termination_reasons\"\\s*:\\s*\\[([^\\]]*)\\]", RegexOptions.IgnoreCase | RegexOptions.Singleline);
                    if (m.Success && m.Groups[1].Value.IndexOf("\"" + terminationReason + "\"", StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
                }
            }
            catch { }
            return false;
        }

        private static bool TrySendPipe(string jsonLine, int timeoutMs)
        {
            try
            {
                using (var client = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.None))
                {
                    client.Connect(timeoutMs);
                    byte[] payload = Encoding.UTF8.GetBytes(jsonLine + "\n");
                    client.Write(payload, 0, payload.Length);
                    client.Flush();
                    try { client.WaitForPipeDrain(); } catch { }
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        private static int Main(string[] args)
        {
            string cmdOut = string.Empty;
            string toolOut = string.Empty;
            try
            {
                string cliCmd = string.Empty;
                bool isControlCmd = false;
                for (int i = 0; i < args.Length; i++)
                {
                    if (args[i].Equals("--event", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    {
                        cliCmd = args[++i];
                    }
                    else if (args[i].Equals("--cmd", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    {
                        cliCmd = args[++i];
                        isControlCmd = true;
                    }
                }

                string stdinText = isControlCmd ? string.Empty : ReadStdinBounded(60);

                string hookEvent = !string.IsNullOrEmpty(cliCmd) ? cliCmd : ExtractJsonString(stdinText, "hookEventName");
                if (string.IsNullOrEmpty(hookEvent)) hookEvent = "stop";
                string cmd = hookEvent.Trim().ToLowerInvariant();
                cmdOut = cmd;
                string terminationReason = ExtractJsonString(stdinText, "terminationReason");
                string conversationId = ExtractJsonString(stdinText, "conversationId");
                string fullyIdle = ExtractJsonBool(stdinText, "fullyIdle");
                if (cmd == "stop" && !string.IsNullOrEmpty(stdinText) && string.IsNullOrEmpty(fullyIdle))
                {
                    // proto3 omits boolean false fields; non-empty Stop payload without fullyIdle:true means background tasks are still running
                    fullyIdle = "false";
                }
                string toolName = ExtractJsonString(stdinText, "name");
                toolOut = toolName;

                string binDir = AppDomain.CurrentDomain.BaseDirectory;
                string configPath = ResolveConfigPath(binDir);
                string daemonPath = Path.Combine(binDir, "badge-daemon.exe");

                if (cmd != "quit" && cmd != "clear" && cmd != "ping" && cmd != "attention")
                {
                    if (IsDisabledOrIgnored(configPath, cmd, terminationReason))
                    {
                        EmitJson(cmd, toolName);
                        return 0;
                    }
                }

                var sb = new StringBuilder(192);
                sb.Append("{\"cmd\":\"").Append(EscapeJson(cmd)).Append("\"");
                if (!string.IsNullOrEmpty(terminationReason))
                    sb.Append(",\"terminationReason\":\"").Append(EscapeJson(terminationReason)).Append("\"");
                if (!string.IsNullOrEmpty(conversationId))
                    sb.Append(",\"conversationId\":\"").Append(EscapeJson(conversationId)).Append("\"");
                if (!string.IsNullOrEmpty(fullyIdle))
                    sb.Append(",\"fullyIdle\":\"").Append(fullyIdle).Append("\"");
                if (!string.IsNullOrEmpty(toolName))
                    sb.Append(",\"toolName\":\"").Append(EscapeJson(toolName)).Append("\"");
                sb.Append("}");

                if (!TrySendPipe(sb.ToString(), 40))
                {
                    if (cmd != "quit" && cmd != "clear" && cmd != "ping" && File.Exists(daemonPath))
                    {
                        string spawnArgs = "--initial-event=" + cmd;
                        if (!string.IsNullOrEmpty(terminationReason))
                        {
                            string safeReason = terminationReason.Replace("\"", "").Replace(" ", "");
                            spawnArgs += " --termination-reason=" + safeReason;
                        }
                        if (!string.IsNullOrEmpty(fullyIdle))
                        {
                            spawnArgs += " --fully-idle=" + fullyIdle;
                        }
                        NativeLaunch.SpawnDetached(daemonPath, spawnArgs, binDir);
                    }
                }
            }
            catch
            {
                // Fail open
            }

            EmitJson(cmdOut, toolOut);
            return 0;
        }

        private static void EmitJson(string cmd, string toolName)
        {
            try
            {
                string payload = (cmd == "pretooluse" && toolName.Equals("ask_question", StringComparison.OrdinalIgnoreCase))
                    ? "{\"decision\":\"allow\"}\n"
                    : "{}\n";
                using (var stdout = Console.OpenStandardOutput())
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(payload);
                    stdout.Write(bytes, 0, bytes.Length);
                    stdout.Flush();
                }
            }
            catch { }
        }
    }
}
