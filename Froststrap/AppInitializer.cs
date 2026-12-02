// SPDX-FileCopyrightText: 2026 Froststrap
//
// SPDX-License-Identifier: MPL-2.0

using System.Reflection;
using System.Runtime.InteropServices;
using Froststrap;
using Froststrap.Backend;

internal static class AppInitializer
{
    public static void InitializeNativeResolvers()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            App.Logger.Debug("Initializing Dll Native Resolvers");
            NativeLibrary.SetDllImportResolver(
                typeof(NativeNotify).Assembly,
                ResolveNativeLibrary
            );
        }
    }

    private static IntPtr ResolveNativeLibrary(
        string libraryName,
        Assembly assembly,
        DllImportSearchPath? searchPath)
    {
        string baseDir = AppContext.BaseDirectory;
        string extension = RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? ".dylib" : ".so";

        string fileName = libraryName;
        if (!fileName.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
        {
            fileName = $"lib{libraryName}{extension}";
        }

        string[] candidatePaths =
        [
            // Same folder as executable
            Path.Combine(baseDir, fileName),
            Path.Combine(baseDir, libraryName),

            // Bundle Frameworks
            Path.Combine(baseDir, "..", "Frameworks", fileName),
            Path.Combine(baseDir, "..", "Frameworks", libraryName)
        ];

        foreach (string relativePath in candidatePaths)
        {
            string fullPath = Path.GetFullPath(relativePath);

            if (File.Exists(fullPath) && NativeLibrary.TryLoad(fullPath, out IntPtr handle)) return handle;
        }

        return IntPtr.Zero;
    }
}
