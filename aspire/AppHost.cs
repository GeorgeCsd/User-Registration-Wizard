// AppHost.cs - Aspire distributed application model
// See: https://aspire.dev/

using Aspire;

var builder = DistributedApplication.CreateBuilder(args);

// Add PostgreSQL database service named "db" and a database within it called "appdata".
var postgres = builder.AddPostgres("db").AddDatabase("registerwizard");

// Migrations project (runs dotnet-ef against the Data project)
var migrations = builder.AddProject("migrations", "../Backend/Persistence/Persistence.csproj")
    .WithReference(postgres);

// API (Server) project now lives under Backend and is the canonical server entrypoint
var api = builder.AddProject("api", "../Backend/UserRegistrationsWizard.Server/UserRegistrationsWizard.Server.csproj")
    .WithReference(postgres)
    .WithReference(migrations);

// Background service
var service = builder.AddProject("service", "../Backend/UserRegistrationsWizard.Service/UserRegistrationsWizard.Service.csproj")
    .WithReference(postgres);

// Frontend (Angular) - references the API
var frontend = builder.AddViteApp("frontend", "../frontend")
    .WithHttpEndpoint(env: "PORT")
    .WithReference(api);

builder.Build().Run();
