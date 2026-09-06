using System;
using System.IO;
using System.Linq;
#if WINDOWS
using Microsoft.Win32;
#endif

namespace Aspire.Helpers;

internal static class DatabaseBootstrapHelper
{
    public const string DefaultDatabaseName = "appUsers";
    public const int DefaultDatabasePort = 5432;

    /// <summary>
    /// Get the database name to use. If not run mode, return the default name.
    /// Otherwise try to infer from the repository; fall back to default.
    /// </summary>
    public static string GetDatabaseName(bool isRunMode)
    {
        if (!isRunMode)
            return DefaultDatabaseName;

        try
        {
            var repoRoot = FindRepositoryRoot(Directory.GetCurrentDirectory());
            if (repoRoot is null)
                return DefaultDatabaseName;

            // Try to find a Persistence project and use its folder name as a hint
            var persistenceProj = Directory.EnumerateFiles(repoRoot, "*Persistence*.csproj", SearchOption.AllDirectories).FirstOrDefault();
            if (persistenceProj is not null)
            {
                var dirName = new DirectoryInfo(Path.GetDirectoryName(persistenceProj)!).Name;
                return dirName + "_db"; // simple derivation to avoid collisions
            }

            return DefaultDatabaseName;
        }
        catch
        {
            return DefaultDatabaseName;
        }
    }

    /// <summary>
    /// Get the database port to use. Reads PG env vars first, then registry on Windows, then default.
    /// </summary>
    public static int GetDatabasePort()
    {
        // environment overrides
        var env = Environment.GetEnvironmentVariable("DB_PORT") ?? Environment.GetEnvironmentVariable("PGPORT") ?? Environment.GetEnvironmentVariable("POSTGRES_PORT");
        if (int.TryParse(env, out var p))
            return p;

#if WINDOWS
        try
        {
            // attempt to read common PostgreSQL registry install entries
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var installs = baseKey.OpenSubKey("SOFTWARE\\PostgreSQL\\Installations");
            if (installs != null)
            {
                foreach (var sub in installs.GetSubKeyNames())
                {
                    using var sk = installs.OpenSubKey(sub);
                    var portVal = sk?.GetValue("Port")?.ToString();
                    if (int.TryParse(portVal, out var regPort))
                        return regPort;
                }
            }
        }
        catch
        {
            // ignore and fall back
        }
#endif

        return DefaultDatabasePort;
    }

    private static string? FindRepositoryRoot(string start)
    {
        var dir = new DirectoryInfo(start);
        while (dir != null)
        {
            if (Directory.EnumerateFiles(dir.FullName, "*.sln").Any() || Directory.Exists(Path.Combine(dir.FullName, ".git")))
                return dir.FullName;

            dir = dir.Parent;
        }

        return null;
    }

    // Public helper to get the repository root starting from the provided working directory.
    public static string? GetRepositoryRoot(string? start = null)
    {
        var s = start ?? Directory.GetCurrentDirectory();
        return FindRepositoryRoot(s);
    }
}
