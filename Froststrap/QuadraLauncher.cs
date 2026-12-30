// SPDX-FileCopyrightText: 2026 Froststrap
//
// SPDX-License-Identifier: MPL-2.0

using System.ComponentModel;

namespace Froststrap
{
    /// <summary>
    /// Launches Roblox Player and Roblox Studio on Linux through Quadra (https://github.com/QuadraHQ/Quadra),
    /// which runs the macOS Roblox client on Rosemary. Quadra installs and updates Roblox itself, so
    /// this class only has to find Quadra and hand it a link or a place file.
    /// </summary>
    internal static class QuadraLauncher
    {
        public const string FlatpakId = "org.quadrahq.Quadra";
        public const string InstallCommand = "curl -fsSL https://quadrahq.org/install.sh | bash";

        // Links Quadra's --roblox / --studio options accept. Anything else is dropped rather than
        // passed on, so a crafted link can never be read by Quadra as one of its own options.
        private static readonly string[] s_playerLinkPrefixes = ["roblox://", "roblox-player:"];
        private static readonly string[] s_studioLinkPrefixes = ["roblox-studio:", "roblox-studio-auth:"];
        private static readonly string[] s_placeExtensions = [".rbxl", ".rbxlx"];

        // How long Quadra gets to fail before Leafstrap assumes the launch went through. Quadra keeps
        // running as the client's parent (or hands the request to an already running Quadra and exits
        // at once), so waiting for it to exit would hold Leafstrap open for the whole session.
        private static readonly TimeSpan s_startupGrace = TimeSpan.FromSeconds(4);

        internal sealed record Install(string FileName, bool IsFlatpak);

        /// <summary>
        /// Finds Quadra: the AppImage or native binary its install script puts in ~/.local/bin,
        /// a "quadra" on PATH, or the Flatpak. Returns null when none is installed.
        /// </summary>
        public static Install? Locate()
        {
            string? binHome = Environment.GetEnvironmentVariable("XDG_BIN_HOME");
            if (string.IsNullOrWhiteSpace(binHome))
                binHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin");

            foreach (string name in new[] { "Quadra.AppImage", "quadra" })
            {
                string candidate = Path.Combine(binHome, name);
                if (File.Exists(candidate))
                    return new Install(candidate, false);
            }

            string? onPath = FindOnPath("quadra");
            if (onPath != null)
                return new Install(onPath, false);

            if (IsFlatpakInstalled())
                return new Install("flatpak", true);

            return null;
        }

        /// <summary>
        /// Starts Quadra for the given launch and returns once it has either failed or been running
        /// long enough that the launch can be considered handed over.
        /// </summary>
        /// <exception cref="IOException">Quadra could not be started, or exited with an error.</exception>
        public static async Task StartAsync(Install install, LaunchMode mode)
        {
            bool studio = mode is LaunchMode.Studio or LaunchMode.StudioAuth;
            var start = CreateStartInfo(install, studio, App.LaunchSettings.RobloxLaunchArgs, studio ? App.LaunchSettings.StudioFile : null);

            Process process;
            try
            {
                process = Process.Start(start) ?? throw new IOException("Quadra did not start.");
            }
            catch (Win32Exception ex)
            {
                throw new IOException($"Quadra could not be started: {ex.Message}", ex);
            }

            using (process)
            {
                App.Logger.Info($"Started Quadra ({(studio ? "Studio" : "Player")}) with PID {process.Id}");

                await Task.WhenAny(process.WaitForExitAsync(), Task.Delay(s_startupGrace));

                if (process.HasExited && process.ExitCode != 0)
                    throw new IOException($"Quadra exited with code {process.ExitCode}.");
            }
        }

        internal static ProcessStartInfo CreateStartInfo(Install install, bool studio, string? link, string? placeFile)
        {
            var start = new ProcessStartInfo(install.FileName) { UseShellExecute = false };
            var gpuEnvironment = Utility.LinuxGraphicsAdapter.LaunchEnvironment();

            if (install.IsFlatpak)
            {
                start.ArgumentList.Add("run");
                if (placeFile != null)
                    start.ArgumentList.Add("--file-forwarding");
                foreach (var pair in gpuEnvironment)
                    start.ArgumentList.Add($"--env={pair.Key}={pair.Value}");
                start.ArgumentList.Add(FlatpakId);
            }
            else
            {
                foreach (var pair in gpuEnvironment)
                    start.Environment[pair.Key] = pair.Value;
            }

            start.ArgumentList.Add(studio ? "--studio" : "--roblox");

            if (placeFile != null)
            {
                if (!File.Exists(placeFile) || !s_placeExtensions.Contains(Path.GetExtension(placeFile), StringComparer.OrdinalIgnoreCase))
                    throw new IOException("Quadra can only open an existing .rbxl or .rbxlx place file.");

                string fullPath = Path.GetFullPath(placeFile);
                if (install.IsFlatpak)
                {
                    start.ArgumentList.Add("@@");
                    start.ArgumentList.Add(fullPath);
                    start.ArgumentList.Add("@@");
                }
                else
                {
                    start.ArgumentList.Add(fullPath);
                }
            }
            else if (IsAcceptedLink(link, studio))
            {
                start.ArgumentList.Add(link!.Trim());
            }

            return start;
        }

        internal static bool IsAcceptedLink(string? link, bool studio)
        {
            if (string.IsNullOrWhiteSpace(link))
                return false;

            string trimmed = link.Trim();
            string[] prefixes = studio ? s_studioLinkPrefixes : s_playerLinkPrefixes;
            return prefixes.Any(prefix => trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        }

        private static string? FindOnPath(string name)
        {
            string path = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                string candidate = Path.Combine(directory, name);
                if (File.Exists(candidate))
                    return candidate;
            }

            return null;
        }

        private static bool IsFlatpakInstalled()
        {
            try
            {
                var info = new ProcessStartInfo("flatpak")
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                info.ArgumentList.Add("info");
                info.ArgumentList.Add(FlatpakId);

                using var process = Process.Start(info);
                if (process == null)
                    return false;

                process.OutputDataReceived += (_, _) => { };
                process.ErrorDataReceived += (_, _) => { };
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();

                if (!process.WaitForExit(5000))
                {
                    try { process.Kill(); } catch (InvalidOperationException) { }
                    return false;
                }

                return process.ExitCode == 0;
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                return false;
            }
        }
    }
}
