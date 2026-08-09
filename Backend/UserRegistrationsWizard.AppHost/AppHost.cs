// Aspire AppHost for local development
using Aspire;

var builder = DistributedApplication.CreateBuilder(args);

// Postgres database service (Aspire will orchestrate it when using Aspire CLI)
var postgres = builder.AddPostgres("db").AddDatabase("appdata");

// Migrations / persistence project
var migrations = builder.AddProject("migrations", "../Persistence/Persistence.csproj")
    .WithReference(postgres);

// API project (server)
var api = builder.AddProject("api", "../UserRegistrationsWizard.Server/UserRegistrationsWizard.Server.csproj")
    .WithReference(postgres)
    .WithReference(migrations);

// Background service / worker
var service = builder.AddProject("service", "../UserRegistrationsWizard.Service/UserRegistrationsWizard.Service.csproj")
    .WithReference(postgres)
    .WithReference(api);

// Frontend: reference the frontend folder (Angular/Vite) if present
var frontend = builder.AddViteApp("frontend", "../../frontend")
    .WithHttpEndpoint(env: "PORT")
    .WithReference(api);

builder.Build().Run();
