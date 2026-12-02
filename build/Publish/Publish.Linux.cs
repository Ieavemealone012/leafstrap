using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Fallout.Common;
using Fallout.Common.IO;
using Serilog;

public partial class Build : FalloutBuild
{
    string GetVersion()
    {
        // This fork retains upstream Git tags, so git describe can report a
        // Froststrap 2.x version even though the Leafstrap package has its own version.
        // Package metadata must come from Leafstrap's project version instead.
        var project = XDocument.Load(GitRoot / "Froststrap" / "Froststrap.csproj");
        return project.Descendants("Version").First().Value.Trim();
    }

    void PublishLinux(string outputDirectory)
    {
        var version = GetVersion();
        // RPM reserves '-' for separating the package release, so represent
        // SemVer prerelease separators with '~' (which also sorts before the
        // corresponding stable version).
        var rpmVersion = version.Replace('-', '~').Replace('+', '_');
        Log.Debug("Detected build version as {ver}", version);
        Log.Debug("Detected RPM version as {ver}", rpmVersion);

        AbsolutePath outputDir      = outputDirectory;
        AbsolutePath appDir         = outputDir / "AppDir";
        AbsolutePath publishDir     = outputDir;

        if (Directory.Exists(appDir))
            Directory.Delete(appDir, recursive: true);

        Directory.CreateDirectory(appDir / "usr" / "bin");
        Directory.CreateDirectory(appDir / "usr" / "share" / "applications");
        Directory.CreateDirectory(appDir / "usr" / "share" / "icons" / "hicolor" / "512x512" / "apps");

        AbsolutePath icon = GitRoot / "Froststrap" / "Leafstrap.png";

        AbsolutePath executable = publishDir / "Leafstrap";
        if (!File.Exists(executable))
        {
            // Publish profiles may honor their own PublishDir instead of the
            // command-line output directory on some SDK/platform combinations.
            executable = GitRoot / "Froststrap" / "bin" / Configuration / "net10.0" / "publish" / "linux-x64" / "Leafstrap";
        }

        if (!File.Exists(executable))
            throw new FileNotFoundException("The published Leafstrap Linux executable was not produced.", executable);

        File.Copy(executable, appDir / "usr" / "bin" / "Leafstrap", overwrite: true);

        string rustProfile = string.Equals(
            Configuration,
            "Release",
            StringComparison.OrdinalIgnoreCase)
                ? "release"
                : "debug";

        AbsolutePath publishedBackend = publishDir / "librbackend.so";
        AbsolutePath cargoBackend = GitRoot / "target" / rustProfile / "librbackend.so";
        AbsolutePath nativeBackend = File.Exists(publishedBackend) ? publishedBackend : cargoBackend;

        if (!File.Exists(nativeBackend))
        {
            throw new FileNotFoundException(
                "The Leafstrap Linux native backend was not produced. Packaging cannot continue.",
                nativeBackend);
        }

        AbsolutePath packagedBackend = appDir / "usr" / "bin" / "librbackend.so";
        File.Copy(nativeBackend, packagedBackend, overwrite: true);
        Log.Information("Included Linux native backend from {Source}", nativeBackend);

        File.Copy(icon, appDir / "leafstrap.png", overwrite: true);
        File.Copy(icon, appDir / "usr" / "share" / "icons" / "hicolor" / "512x512" / "apps" / "leafstrap.png", overwrite: true);

        RunProcess("chmod", $"755 \"{appDir / "usr" / "bin" / "Leafstrap"}\" \"{packagedBackend}\"");

        var desktopEntry = $"""
            [Desktop Entry]
            Type=Application
            Name=Leafstrap
            Comment=A cross-platform Roblox bootstrapper focused on customization
            Exec=Leafstrap %u
            TryExec=Leafstrap
            Icon=leafstrap
            Terminal=false
            Categories=Game;
            MimeType=x-scheme-handler/roblox;x-scheme-handler/roblox-player;
            X-AppImage-Version={version}
            """;

        File.WriteAllText(appDir / "Leafstrap.desktop", desktopEntry);
        File.Copy(appDir / "Leafstrap.desktop",
                  appDir / "usr" / "share" / "applications" / "Leafstrap.desktop",
                  overwrite: true);

        var appRun = """
            #!/bin/sh
            HERE="$(dirname "$(readlink -f "$0")")"
            if [ -n "$APPIMAGE" ]; then
                export LEAFSTRAP_APPIMAGE="$APPIMAGE"
            fi
            export LD_LIBRARY_PATH="$HERE/usr/bin${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"
            exec "$HERE/usr/bin/Leafstrap" "$@"
            """;

        File.WriteAllText(appDir / "AppRun", appRun);
        RunProcess("chmod", $"+x \"{appDir / "AppRun"}\"");

        BuildAppImage(outputDir, appDir);
        BuildRpm(outputDir, appDir, rpmVersion);
        BuildDeb(outputDir, appDir,  version);

        Directory.Delete(appDir, recursive: true);
        File.Delete(outputDir / "appimagetool.AppImage");
        Directory.Delete(outputDir / "rpmbuild", recursive: true);

        Log.Information("Linux builds complete");
    }

    void BuildAppImage(AbsolutePath buildDir, AbsolutePath appDir)
    {
        string tool = "appimagetool";

        if (!IsOnPath("appimagetool"))
        {
            AbsolutePath toolPath = buildDir / "appimagetool.AppImage";
            Log.Information("appimagetool not found on PATH, downloading to {path}", toolPath);
            RunProcess("curl",
                $"-L --fail -o \"{toolPath}\" " +
                "https://github.com/AppImage/AppImageKit/releases/download/continuous/appimagetool-x86_64.AppImage");
            RunProcess("chmod", $"+x \"{toolPath}\"");
            tool = toolPath;
        }

        Environment.SetEnvironmentVariable("ARCH", "x86_64");
        Environment.SetEnvironmentVariable("SOURCE_DATE_EPOCH", null);

        Log.Information("Building AppImage");
        RunProcess(tool,
            $"--appimage-extract-and-run \"{appDir}\" \"{buildDir / "Leafstrap-linux-x64.AppImage"}\"");
    }

    void BuildRpm(AbsolutePath outputDir, AbsolutePath appDir, string rpmVersion)
    {
        AbsolutePath topDir = outputDir / "rpmbuild";

        foreach (var sub in new[] { "BUILD", "BUILDROOT", "RPMS", "SOURCES", "SPECS", "SRPMS" })
            Directory.CreateDirectory(topDir / sub);

        AbsolutePath spec = FalloutRoot / "Publish" / "fedora" / "froststrap-rpm.spec";

        Log.Information("Building RPM from {spec}", spec);
        RunProcess("rpmbuild",
            $"-bb \"{spec}\" " +
            $"--define \"_topdir {topDir}\" " +
            $"--define \"_leafstrap_appdir {appDir}\" " +
            $"--define \"leafstrap_version {rpmVersion}\"");

        var rpm = Directory
            .EnumerateFiles(topDir / "RPMS", "*.rpm", SearchOption.AllDirectories)
            .OrderBy(File.GetLastWriteTimeUtc)
            .LastOrDefault();

        if (rpm is null)
            throw new InvalidOperationException($"rpmbuild produced no .rpm under {topDir / "RPMS"}");

        File.Copy(rpm, outputDir / "Leafstrap-linux-x64.rpm", overwrite: true);
    }

    void BuildDeb(AbsolutePath outputDir, AbsolutePath appDir, string version)
    {
        // Keep AppImage-only root files and symlinks out of the Debian payload.
        // A dedicated package root also makes repeated builds deterministic.
        AbsolutePath packageRoot = outputDir / "deb-root";
        if (Directory.Exists(packageRoot))
            Directory.Delete(packageRoot, recursive: true);

        Directory.CreateDirectory(packageRoot);
        RunProcess("cp", $"-a \"{appDir / "usr"}\" \"{packageRoot / "usr"}\"");

        AbsolutePath debianDir = packageRoot / "DEBIAN";
        Directory.CreateDirectory(debianDir);

        var control = $"""
            Package: leafstrap
            Version: {version}
            Architecture: amd64
            Maintainer: Ieavemealone012
            Depends: libicu-dev
            Description: Roblox bootstrapper and mod manager

            """;

        File.WriteAllText(debianDir / "control", control);

        File.Copy(FalloutRoot / "Publish" / "debian" / "postinst", debianDir / "postinst", overwrite: true);
        RunProcess("chmod", $"755 \"{debianDir / "postinst"}\"");

        Log.Information("Building .deb");
        var (exitCode, stdout, stderr) = RunProcessCaptured(
            "dpkg-deb",
            $"--root-owner-group --build \"{packageRoot}\" \"{outputDir / "Leafstrap-linux-x64.deb"}\"");

        if (!string.IsNullOrWhiteSpace(stdout))
            Log.Information("{DpkgOutput}", stdout.Trim());
        if (!string.IsNullOrWhiteSpace(stderr))
            Log.Information("{DpkgErrorOutput}", stderr.Trim());

        if (exitCode != 0)
        {
            // Surface the actual dpkg failure in GitHub's check annotations.
            string detail = (stderr + "\n" + stdout).Trim().Replace("\r", " ").Replace("\n", "%0A");
            Console.WriteLine($"::error title=Debian package failed::{detail}");
            throw new Exception($"dpkg-deb failed with exit code {exitCode}");
        }

        Directory.Delete(packageRoot, recursive: true);
    }

    static bool IsOnPath(string exe) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator)
            .Where(d => !string.IsNullOrWhiteSpace(d))
            .Any(d => File.Exists(Path.Combine(d, exe)));
}
