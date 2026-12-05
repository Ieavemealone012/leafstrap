// SPDX-License-Identifier: MPL-2.0
namespace Froststrap.Utility;

internal sealed record LinuxGraphicsAdapter(string Id, string Name)
{
    internal static List<LinuxGraphicsAdapter> Detect()
    {
        List<LinuxGraphicsAdapter> result = [new("", "Automatic")];
        const string drm = "/sys/class/drm";
        if (!OperatingSystem.IsLinux() || !Directory.Exists(drm))
            return result;

        foreach (string node in Directory.GetDirectories(drm, "renderD*").Order())
        {
            try
            {
                var device = new DirectoryInfo(Path.Combine(node, "device")).ResolveLinkTarget(true);
                if (device is null || !Regex.IsMatch(device.Name, @"^[0-9a-f]{4}:[0-9a-f]{2}:[0-9a-f]{2}\.[0-7]$"))
                    continue;

                string? driver = new DirectoryInfo(Path.Combine(device.FullName, "driver")).ResolveLinkTarget(true)?.Name;
                if (driver == "nvidia")
                {
                    if (!result.Any(adapter => adapter.Id == "nvidia"))
                        result.Add(new("nvidia", "NVIDIA (PRIME offload)"));
                    continue;
                }

                string? vendor = driver switch
                {
                    "amdgpu" or "radeon" => "AMD",
                    "i915" or "xe" => "Intel",
                    "nouveau" => "NVIDIA (Mesa)",
                    _ => null
                };
                if (vendor is not null)
                    result.Add(new("pci-" + device.Name.Replace(':', '_').Replace('.', '_'), $"{vendor} · {device.Name}"));
            }
            catch (IOException) { /* The device may have been unplugged. */ }
            catch (UnauthorizedAccessException) { /* Skip inaccessible devices. */ }
        }
        return result;
    }

    internal static Dictionary<string, string> LaunchEnvironment()
    {
        var result = new Dictionary<string, string>();
        var adapter = Detect().Find(item => item.Id == App.Settings.Prop.LinuxGraphicsAdapterId);
        if (adapter is null || adapter.Id.Length == 0)
            return result;

        if (adapter.Id == "nvidia")
        {
            result["__NV_PRIME_RENDER_OFFLOAD"] = "1";
            result["__GLX_VENDOR_LIBRARY_NAME"] = "nvidia";
            result["__VK_LAYER_NV_optimus"] = "NVIDIA_only";
        }
        else
            result["DRI_PRIME"] = adapter.Id;
        return result;
    }
}
