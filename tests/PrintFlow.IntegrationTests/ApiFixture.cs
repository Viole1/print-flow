using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Hosting;
using Testcontainers.PostgreSql;

namespace PrintFlow.IntegrationTests;

/// <summary>One PostgreSQL container and one API host shared by all integration tests.</summary>
public sealed class ApiFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:16-alpine").Build();
    private readonly string _storageRoot = Path.Combine(Path.GetTempPath(), "printflow-it-" + Guid.NewGuid().ToString("N"));
    private WebApplicationFactory<Program> _factory = null!;

    public const string OperatorEmail = "operator@printflow.local";
    public const string OperatorPassword = "Operator#12345";

    public IServiceProvider Services => _factory.Services;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(Environments.Development);
            builder.UseSetting("ConnectionStrings:Default", _postgres.GetConnectionString());
            builder.UseSetting("ArtworkStorage:RootPath", Path.Combine(_storageRoot, "artworks"));
            builder.UseSetting("DocumentStorage:RootPath", Path.Combine(_storageRoot, "documents"));
            builder.UseSetting("Seed:Operator:Email", OperatorEmail);
            builder.UseSetting("Seed:Operator:Password", OperatorPassword);
        });
    }

    /// <summary>A client with its own cookie jar, i.e. its own session.</summary>
    public ApiSession NewSession() => new(_factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        HandleCookies = true,
        AllowAutoRedirect = false
    }));

    public async Task DisposeAsync()
    {
        _factory.Dispose();
        await _postgres.DisposeAsync();
        if (Directory.Exists(_storageRoot))
        {
            Directory.Delete(_storageRoot, recursive: true);
        }
    }
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFixture>
{
    public const string Name = "api";
}
