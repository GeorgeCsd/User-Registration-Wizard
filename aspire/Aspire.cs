using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Aspire.Helpers;

namespace Aspire
{
    // Minimal Aspire shim that records resources added in AppHost and
    // performs a simple orchestration: start Postgres (via Docker) if needed,
    // start project processes (dotnet run) and a frontend (npm), and expose a
    // tiny HTTP dashboard at http://localhost:5050.

    public class DistributedApplication
    {
        public static DistributedApplicationBuilder CreateBuilder(string[] args) => new DistributedApplicationBuilder(args);
    }

    public class DistributedApplicationBuilder
    {
        internal List<PostgresBuilder> Postgres = new();
        internal List<ProjectBuilder> Projects = new();
        internal List<ViteAppBuilder> ViteApps = new();

        public ExecutionContext ExecutionContext { get; } = new ExecutionContext();
        public EnvInfo Env { get; } = new EnvInfo();

        public DistributedApplicationBuilder(string[]? args = null)
        {
            // Treat absence of args as run-mode for local development
            ExecutionContext.IsRunMode = true;
            Env.EnvironmentName = Environment.GetEnvironmentVariable("ASPIRE_ENVIRONMENT") ?? Environment.MachineName;
        }

        public PostgresBuilder AddPostgres(string name)
        {
            var p = new PostgresBuilder(name);
            Postgres.Add(p);
            return p;
        }

        public ProjectBuilder AddProject(string name, string path)
        {
            var p = new ProjectBuilder(name, path);
            Projects.Add(p);
            return p;
        }

        public ViteAppBuilder AddViteApp(string name, string path)
        {
            var v = new ViteAppBuilder(name, path);
            ViteApps.Add(v);
            return v;
        }

        public DistributedApplicationHost Build() => new DistributedApplicationHost(this);
    }

    public sealed class ExecutionContext
    {
        public bool IsRunMode { get; set; }
    }

    public sealed class EnvInfo
    {
        public string EnvironmentName { get; set; } = "default";
    }

    public class PostgresBuilder
    {
        public string Name { get; }
        public bool UsePgAdmin { get; private set; }
        public string? DataVolume { get; private set; }

        public PostgresBuilder(string name) => Name = name;

        public PostgresBuilder WithPgAdmin(Action<PostgresBuilder>? configure = null)
        {
            UsePgAdmin = true;
            configure?.Invoke(this);
            return this;
        }

        public PostgresBuilder WithDataVolume(string volume)
        {
            DataVolume = volume;
            return this;
        }

        public PostgresBuilder WithOtlpExporter() { return this; }

        public PostgresDatabaseResource AddDatabase(string name)
        {
            return new PostgresDatabaseResource(this, name);
        }
    }

    public class PostgresDatabaseResource
    {
        public PostgresBuilder Builder { get; }
        public string Name { get; }

        public PostgresDatabaseResource(PostgresBuilder builder, string name)
        {
            Builder = builder;
            Name = name;
        }
    }

    public class ProjectBuilder
    {
        public string Name { get; }
        public string Path { get; }
        public List<object> References { get; } = new();

        public ProjectBuilder(string name = "project", string path = "")
        {
            Name = name;
            Path = path;
        }

        public ProjectBuilder WithReference(object reference)
        {
            References.Add(reference);
            return this;
        }

        // Strongly-typed helper used in some AppHost variants; provide generic alias
        public ProjectBuilder WithHttpsEndpoint(bool isProxied = false)
        {
            return this;
        }
    }

    public class ViteAppBuilder
    {
        public string Name { get; }
        public string Path { get; }
        public string? EnvVar { get; private set; }
        public int TargetPort { get; private set; }
        public string RoutePath { get; private set; } = "/";
        public List<object> References { get; } = new();

        public ViteAppBuilder(string name = "vite", string path = "")
        {
            Name = name;
            Path = path;
        }

        public ViteAppBuilder WithHttpEndpoint(string? env = null, int targetPort = 0, string path = "/")
        {
            EnvVar = env;
            TargetPort = targetPort;
            RoutePath = path;
            return this;
        }

        public ViteAppBuilder WithReference(object? reference)
        {
            if (reference != null) References.Add(reference);
            return this;
        }
    }

    internal sealed class ProcessResource
    {
        public string Name { get; init; } = "";
        public string? Url { get; set; }
        public Process? Process { get; set; }
        public string Status { get; set; } = "Starting";
    }

    public class DistributedApplicationHost
    {
        private readonly DistributedApplicationBuilder _builder;
        private readonly List<ProcessResource> _resources = new();
        private readonly IntPtr _childProcessJob;

        public DistributedApplicationHost(DistributedApplicationBuilder builder)
        {
            _builder = builder;
            _childProcessJob = CreateChildProcessJob();
        }

        public void Run()
        {
            Console.WriteLine("Starting Aspire host...");
            AppDomain.CurrentDomain.ProcessExit += (_, _) => ShutdownResources();
            Console.CancelKeyPress += (_, e) =>
            {
                e.Cancel = true;
                _shutdownRequested.Set();
            };

            // Determine DB settings
            var dbPort = DatabaseBootstrapHelper.GetDatabasePort();
            var dbName = DatabaseBootstrapHelper.GetDatabaseName(_builder.ExecutionContext.IsRunMode);

            var dbInUse = PortHelper.IsPortInUse(dbPort);
            var dbUsername = dbInUse ? "postgres" : "user";
            var dbPassword = dbInUse ? "postgres1" : "password";

            if (!dbInUse && _builder.ExecutionContext.IsRunMode && _builder.Postgres.Any())
            {
                Console.WriteLine($"Postgres port {dbPort} is free -- launching Docker container for Postgres (db={dbName})");
                try
                {
                    // Start Postgres container
                    var startCmd = $"run -d --rm --name aspire_postgres -e POSTGRES_PASSWORD=password -e POSTGRES_USER=user -e POSTGRES_DB={dbName} -p {dbPort}:5432 postgres:15";
                    RunDocker(startCmd);

                    // Start PgAdmin if requested by builder
                    if (_builder.Postgres.Any(p => p.UsePgAdmin))
                    {
                        var pgAdminPort = GetFreePort();
                        var startPgAdmin = $"run -d --rm --name aspire_pgadmin -e PGADMIN_DEFAULT_EMAIL=admin@local -e PGADMIN_DEFAULT_PASSWORD=admin -p {pgAdminPort}:80 dpage/pgadmin4";
                        RunDocker(startPgAdmin);
                        _resources.Add(new ProcessResource { Name = "pgAdmin", Url = $"http://localhost:{pgAdminPort}" });
                        Console.WriteLine($"Started pgAdmin at http://localhost:{pgAdminPort}");
                    }

                    _resources.Add(new ProcessResource { Name = "Postgres", Status = "Available" });
                }
                catch (Exception ex)
                {
                    Console.WriteLine("Failed to start Postgres via Docker: " + ex.Message);
                }
            }
            else
            {
                Console.WriteLine($"Using existing Postgres on port {dbPort}");
                _resources.Add(new ProcessResource { Name = "Postgres", Status = "Available" });
            }

            var migrationsResource = new ProcessResource { Name = "Database migrations", Status = "Waiting for API startup" };
            _resources.Add(migrationsResource);

            // Start projects
            foreach (var proj in _builder.Projects)
            {
                if (proj.Name.Equals("migrations", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    // Resolve project path relative to the repo's 'aspire' folder (where AppHost lives)
                    var repoRoot = Aspire.Helpers.DatabaseBootstrapHelper.GetRepositoryRoot(AppContext.BaseDirectory) ?? Directory.GetCurrentDirectory();
                    // Prefer locating the 'aspire' folder by walking up from the running assembly base directory
                    var baseDir = AppContext.BaseDirectory;
                    var dirInfo = new DirectoryInfo(baseDir);
                    DirectoryInfo? aspireDir = null;
                    while (dirInfo != null)
                    {
                        if (string.Equals(dirInfo.Name, "aspire", StringComparison.OrdinalIgnoreCase))
                        {
                            aspireDir = dirInfo;
                            break;
                        }
                        dirInfo = dirInfo.Parent;
                    }
                    var aspireFolder = aspireDir?.FullName ?? Path.Combine(repoRoot, "aspire");
                    var full = Path.GetFullPath(Path.Combine(aspireFolder, proj.Path));
                    Console.WriteLine($"Starting project {proj.Name} at {full}");
                    var isApi = proj.Name.Equals("api", StringComparison.OrdinalIgnoreCase);
                    var url = isApi ? "http://localhost:5000" : null;
                    var arguments = isApi
                        ? $"run --project \"{full}\" --urls {url}"
                        : $"run --project \"{full}\"";
                    var psi = new ProcessStartInfo("dotnet", arguments)
                    {
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                    };
                    if (isApi)
                    {
                        psi.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
                        psi.Environment["ConnectionStrings__DefaultConnection"] =
                            $"Host=localhost;Port={dbPort};Database={dbName};Username={dbUsername};Password={dbPassword};Include Error Detail=true";
                    }

                    var p = Process.Start(psi);
                    if (p != null)
                    {
                        TrackChildProcess(p);
                        var resource = new ProcessResource
                        {
                            Name = proj.Name,
                            Url = isApi ? $"{url}/swagger" : null,
                            Process = p
                        };
                        _resources.Add(resource);
                        _ = RelayOutputAsync(proj.Name, p, resource, migrationsResource);
                        Console.WriteLine(isApi ? $"Started {proj.Name} -> {url}/swagger" : $"Started {proj.Name}");
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Failed to start project {proj.Name}: {ex.Message}");
                }
            }

            // Start vite / frontend apps
            foreach (var app in _builder.ViteApps)
            {
                try
                {
                    var repoRoot = Aspire.Helpers.DatabaseBootstrapHelper.GetRepositoryRoot(AppContext.BaseDirectory) ?? Directory.GetCurrentDirectory();
                    var baseDir2 = AppContext.BaseDirectory;
                    var dirInfo2 = new DirectoryInfo(baseDir2);
                    DirectoryInfo? aspireDir2 = null;
                    while (dirInfo2 != null)
                    {
                        if (string.Equals(dirInfo2.Name, "aspire", StringComparison.OrdinalIgnoreCase))
                        {
                            aspireDir2 = dirInfo2;
                            break;
                        }
                        dirInfo2 = dirInfo2.Parent;
                    }
                    var aspireFolder2 = aspireDir2?.FullName ?? Path.Combine(repoRoot, "aspire");
                    var full = Path.GetFullPath(Path.Combine(aspireFolder2, app.Path));
                    Console.WriteLine($"Starting frontend {app.Name} at {full}");
                    var port = app.TargetPort > 0 ? app.TargetPort : GetFreePort();

                    // Ensure node_modules exists; run `npm ci` if missing
                    var nodeModulesDir = Path.Combine(full, "node_modules");
                    if (!Directory.Exists(nodeModulesDir))
                    {
                        Console.WriteLine($"Installing frontend dependencies in {full} (npm ci)...");
                        try
                        {
                            var installPsi = new ProcessStartInfo("cmd.exe", "/c npm ci")
                            {
                                WorkingDirectory = full,
                                RedirectStandardOutput = true,
                                RedirectStandardError = true,
                                UseShellExecute = false,
                                CreateNoWindow = true,
                            };
                            using var installProc = Process.Start(installPsi);
                            if (installProc != null)
                            {
                                installProc.WaitForExit(5 * 60 * 1000); // wait up to 5 minutes
                                var outp = installProc.StandardOutput.ReadToEnd();
                                var err = installProc.StandardError.ReadToEnd();
                                Console.WriteLine($"[frontend][npm ci] {outp}");
                                if (installProc.ExitCode != 0)
                                {
                                    Console.WriteLine($"npm ci failed: {err}");
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"Failed to run npm ci: {ex.Message}");
                        }
                    }

                    var psi = new ProcessStartInfo("cmd.exe", $"/c npm start -- --port {port}")
                    {
                        WorkingDirectory = full,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                    };

                    // set environment port for npm
                    psi.Environment[app.EnvVar ?? "PORT"] = port.ToString();

                    var p = Process.Start(psi);
                    if (p != null)
                    {
                        TrackChildProcess(p);
                        var url = $"http://localhost:{port}{(app.RoutePath.StartsWith('/') ? app.RoutePath : $"/{app.RoutePath}")}";
                        var resource = new ProcessResource { Name = app.Name, Url = url, Process = p };
                        _resources.Add(resource);
                        _ = RelayOutputAsync(app.Name, p, resource);
                        Console.WriteLine($"Started {app.Name} -> {url}");
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Failed to start frontend {app.Name}: {ex.Message}");
                }
            }

            // Start a tiny HTTP dashboard
            var dashboardPort = 5050;
            var listener = new HttpListener();
            var prefix = $"http://localhost:{dashboardPort}/";
            listener.Prefixes.Add(prefix);
            listener.Start();
            Console.WriteLine($"Aspire dashboard running at: http://localhost:{dashboardPort}");

            // Serve requests in background
            _ = Task.Run(() =>
            {
                while (listener.IsListening)
                {
                    try
                    {
                        var ctx = listener.GetContext();
                        using var resp = ctx.Response;
                        var html = BuildDashboardHtml();
                        var bytes = Encoding.UTF8.GetBytes(html);
                        resp.ContentType = "text/html; charset=utf-8";
                        resp.ContentLength64 = bytes.Length;
                        resp.OutputStream.Write(bytes, 0, bytes.Length);
                    }
                    catch (HttpListenerException) { break; }
                    catch (Exception ex) { Console.WriteLine("Dashboard error: " + ex.Message); }
                }
            });

            Console.WriteLine("Press Ctrl+C to exit. Logs are printed to the console.");
            // Keep running until cancelled
            _shutdownRequested.Wait();

            Console.WriteLine("Shutting down resources...");
            try { listener.Stop(); } catch { }
            ShutdownResources();
        }

        private readonly ManualResetEventSlim _shutdownRequested = new(false);

        private void ShutdownResources()
        {
            foreach (var r in _resources)
            {
                try
                {
                    if (r.Process != null && !r.Process.HasExited)
                    {
                        r.Process.Kill(true);
                        r.Process.WaitForExit(2000);
                    }
                }
                catch { }
            }

            // attempt to stop docker containers we started
            TryStopDockerContainer("aspire_pgadmin");
            TryStopDockerContainer("aspire_postgres");
            if (_childProcessJob != IntPtr.Zero)
            {
                CloseHandle(_childProcessJob);
            }
        }

        private static IntPtr CreateChildProcessJob()
        {
            if (!OperatingSystem.IsWindows())
            {
                return IntPtr.Zero;
            }

            var job = CreateJobObject(IntPtr.Zero, null);
            if (job == IntPtr.Zero)
            {
                return IntPtr.Zero;
            }

            var limits = new JobObjectExtendedLimitInformation
            {
                BasicLimitInformation = new JobObjectBasicLimitInformation { LimitFlags = 0x2000 }
            };
            if (!SetInformationJobObject(job, 9, ref limits, (uint)Marshal.SizeOf<JobObjectExtendedLimitInformation>()))
            {
                CloseHandle(job);
                return IntPtr.Zero;
            }

            return job;
        }

        private void TrackChildProcess(Process process)
        {
            if (_childProcessJob != IntPtr.Zero && !AssignProcessToJobObject(_childProcessJob, process.Handle))
            {
                Console.WriteLine($"Could not attach {process.ProcessName} to the host shutdown job.");
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JobObjectBasicLimitInformation
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize;
            public UIntPtr MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IoCounters
        {
            public ulong ReadOperationCount;
            public ulong WriteOperationCount;
            public ulong OtherOperationCount;
            public ulong ReadTransferCount;
            public ulong WriteTransferCount;
            public ulong OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JobObjectExtendedLimitInformation
        {
            public JobObjectBasicLimitInformation BasicLimitInformation;
            public IoCounters IoInfo;
            public UIntPtr ProcessMemoryLimit;
            public UIntPtr JobMemoryLimit;
            public UIntPtr PeakProcessMemoryUsed;
            public UIntPtr PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateJobObject(IntPtr jobAttributes, string? name);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetInformationJobObject(IntPtr job, int informationClass, ref JobObjectExtendedLimitInformation information, uint informationLength);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr handle);

        private string BuildDashboardHtml()
        {
            var sb = new StringBuilder();
            sb.Append("<html><head><title>Aspire Dashboard</title>");
            sb.Append("<style>body{font-family:Segoe UI,Arial;margin:20px;}table{border-collapse:collapse;width:100%}td,th{border:1px solid #ddd;padding:8px}th{background:#333;color:#fff}</style>");
            sb.Append("</head><body>");
            sb.Append($"<h1>Aspire dashboard - {DateTime.Now}</h1>");
            sb.Append("<meta http-equiv=\"refresh\" content=\"3\"><table><tr><th>Name</th><th>URL</th><th>Status</th></tr>");
            foreach (var r in _resources)
            {
                var status = r.Process is { HasExited: true }
                    ? r.Process.ExitCode == 0 ? "Completed" : $"Failed (exit {r.Process.ExitCode})"
                    : r.Status;
                var apiProcess = _resources.FirstOrDefault(resource => resource.Name.Equals("api", StringComparison.OrdinalIgnoreCase))?.Process;
                if (r.Name.Equals("Database migrations", StringComparison.OrdinalIgnoreCase) &&
                    apiProcess is { HasExited: true } && apiProcess.ExitCode != 0)
                {
                    status = "Failed";
                }
                sb.Append($"<tr><td>{WebUtility.HtmlEncode(r.Name)}</td><td>");
                if (!string.IsNullOrEmpty(r.Url))
                {
                    if (r.Url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                        sb.Append($"<a href=\"{r.Url}\">{r.Url}</a>");
                }
                sb.Append($"</td><td>{WebUtility.HtmlEncode(status)}</td></tr>");
            }
            sb.Append("</table>");
            sb.Append("</body></html>");
            return sb.ToString();
        }

        private static void RunDocker(string args)
        {
            var psi = new ProcessStartInfo("docker", args)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            if (p != null)
            {
                p.WaitForExit(10000);
                var outp = p.StandardOutput.ReadToEnd();
                var err = p.StandardError.ReadToEnd();
                if (p.ExitCode != 0)
                    throw new InvalidOperationException($"docker failed: {err} {outp}");
            }
        }

        private static void TryStopDockerContainer(string name)
        {
            try
            {
                var psi = new ProcessStartInfo("docker", $"stop {name}") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
                using var p = Process.Start(psi);
                p?.WaitForExit(5000);
            }
            catch { }
        }

        private static int GetFreePort()
        {
            using var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            var port = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return port;
        }

        private static async System.Threading.Tasks.Task RelayOutputAsync(string name, Process p, ProcessResource resource, ProcessResource? migrationsResource = null)
        {
            try
            {
                var t1 = Task.Run(async () =>
                {
                    var reader = p.StandardOutput;
                    string? line;
                    while ((line = await reader.ReadLineAsync()) != null)
                    {
                        Console.WriteLine($"[{name}] {line}");
                        if (name.Equals("api", StringComparison.OrdinalIgnoreCase) && line.Contains("Now listening on:", StringComparison.OrdinalIgnoreCase))
                        {
                            resource.Status = "Running";
                            if (migrationsResource != null)
                            {
                                migrationsResource.Status = "Succeeded";
                            }
                        }
                        else if (line.Contains("Application started", StringComparison.OrdinalIgnoreCase))
                        {
                            resource.Status = "Running";
                        }
                    }
                });

                var t2 = Task.Run(async () =>
                {
                    var reader = p.StandardError;
                    string? line;
                    while ((line = await reader.ReadLineAsync()) != null)
                        Console.WriteLine($"[{name}][ERR] {line}");
                });

                await Task.WhenAll(t1, t2);
            }
            catch { }
        }
    }
}
