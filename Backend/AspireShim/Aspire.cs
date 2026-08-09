namespace Aspire
{
    public class DistributedApplication
    {
        public static DistributedApplicationBuilder CreateBuilder(string[] args) => new DistributedApplicationBuilder();
    }

    public class DistributedApplicationBuilder
    {
        public PostgresBuilder AddPostgres(string name) => new PostgresBuilder();
        public ProjectBuilder AddProject(string name, string path) => new ProjectBuilder();
        public ViteAppBuilder AddViteApp(string name, string path) => new ViteAppBuilder();
        public DistributedApplicationHost Build() => new DistributedApplicationHost();
    }

    public class PostgresBuilder
    {
        public PostgresBuilder AddDatabase(string name) => this;
    }

    public class ProjectBuilder
    {
        public ProjectBuilder WithReference(object reference) => this;
    }

    public class ViteAppBuilder
    {
        public ViteAppBuilder WithHttpEndpoint(string env = null, int targetPort = 0) => this;
        public ViteAppBuilder WithReference(object reference) => this;
    }

    public class DistributedApplicationHost
    {
        public void Run() { }
    }
}
