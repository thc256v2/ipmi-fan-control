using System.Diagnostics;
using System.Runtime.Versioning;

namespace IpmiFanControl.Infrastructure.Ipmi;

public sealed class IpmitoolLocator
{
    private static readonly string[] CandidateRelativePaths =
    [
        "ipmitool.exe",
        "ipmitool\\ipmitool.exe",
        "tools\\ipmitool.exe",
        "bin\\ipmitool.exe"
    ];

    private static readonly string[] CandidateRoots =
    [
        @"C:\ipmitool",
        @"C:\tools\ipmitool",
        @"C:\Program Files\ipmitool",
        @"C:\Program Files (x86)\ipmitool",
        @"C:\Program Files\Dell\SysMgt\bmc",
        @"C:\Program Files (x86)\Dell\SysMgt\bmc",
        @"C:\OpenIPMI",
        @"C:\msys64\usr\bin",
        @"C:\msys64\mingw64\bin",
        @"C:\cygwin64\bin",
        @"C:\ProgramData\chocolatey\bin"
    ];

    public string? Find(string? configuredPath = null)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath) && File.Exists(configuredPath))
        {
            return Path.GetFullPath(configuredPath);
        }

        var fromPath = FindOnPath("ipmitool.exe") ?? FindOnPath("ipmitool");
        if (fromPath is not null)
        {
            return fromPath;
        }

        foreach (var root in CandidateRoots)
        {
            var direct = Path.Combine(root, "ipmitool.exe");
            if (File.Exists(direct))
            {
                return direct;
            }

            if (Directory.Exists(root))
            {
                try
                {
                    var hit = Directory.EnumerateFiles(root, "ipmitool.exe", SearchOption.AllDirectories).FirstOrDefault();
                    if (hit is not null)
                    {
                        return hit;
                    }
                }
                catch
                {
                    // ignore inaccessible trees
                }
            }
        }

        var appBase = AppContext.BaseDirectory;
        foreach (var relative in CandidateRelativePaths)
        {
            var candidate = Path.Combine(appBase, relative);
            if (File.Exists(candidate))
            {
                return Path.GetFullPath(candidate);
            }
        }

        return null;
    }

    public async Task<(bool Ok, string? Path, string? Version, string? Error)> VerifyAsync(string? configuredPath, CancellationToken ct = default)
    {
        var path = Find(configuredPath);
        if (path is null)
        {
            return (false, null, null, "ipmitool.exe not found. Install a Windows build or set IpmiFanControl:IpmitoolPath.");
        }

        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = path,
                    ArgumentList = { "-V" },
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                }
            };

            process.Start();
            var stdout = await process.StandardOutput.ReadToEndAsync(ct);
            var stderr = await process.StandardError.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);
            var text = string.IsNullOrWhiteSpace(stdout) ? stderr : stdout;
            var version = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();
            if (process.ExitCode != 0 && string.IsNullOrWhiteSpace(version))
            {
                return (false, path, null, $"ipmitool exited with code {process.ExitCode}");
            }

            return (true, path, version, null);
        }
        catch (Exception ex)
        {
            return (false, path, null, ex.Message);
        }
    }

    [SupportedOSPlatform("windows")]
    private static string? FindOnPath(string fileName)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir.Trim('"'), fileName);
                if (File.Exists(candidate))
                {
                    return Path.GetFullPath(candidate);
                }
            }
            catch
            {
                // skip bad PATH entries
            }
        }

        return null;
    }
}
