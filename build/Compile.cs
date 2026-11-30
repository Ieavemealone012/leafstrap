using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Fallout.Common;
using Fallout.Solutions;
using Serilog;

public partial class Build : FalloutBuild
{
	void CompileMain()
	{
		string outputDirectory = System.IO.Path.Combine(OutputRoot, "msbuild");
        System.IO.Directory.CreateDirectory(outputDirectory);
        System.IO.File.WriteAllText(System.IO.Path.Combine(OutputRoot, ".gitignore"), "*");

        var project = Solution.GetProject("Froststrap");
        Log.Information("Froststrap path: {Value}", project.Directory);
        Log.Information("Building {Value}...", project.Path);
        Log.Information("Artifacts will output to: {Value}", outputDirectory);

        string architecture = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64";
        string runtimeIdentifier = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
            ? $"win-{architecture}"
            : RuntimeInformation.IsOSPlatform(OSPlatform.OSX)
                ? $"osx-{architecture}"
                : $"linux-{architecture}";

        Log.Information("Runtime identifier: {Value}", runtimeIdentifier);
        string publishProfile = $"Publish-{runtimeIdentifier}";

        var process = new Process();
        process.StartInfo.FileName = "dotnet";
        
        process.StartInfo.Arguments = $"publish \"{project.Path}\" " +
                                      $"-c {Configuration} " +
                                      $"-r {runtimeIdentifier} " +
                                      $"-o \"{outputDirectory}\" " +
                                      $"-p:PublishProfile={publishProfile} " +
                                      $"-p:PublishReadyToRun=false " +
                                      $"--no-restore " +
                                      $"--nologo";
                                      
        process.StartInfo.UseShellExecute = false;
        
        process.Start();
        process.WaitForExit();

        if (process.ExitCode != 0)
        {
            throw new Exception($"Publish failed for {runtimeIdentifier} with exit code {process.ExitCode}");
        }
	}
}
