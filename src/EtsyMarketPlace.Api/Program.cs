using EtsyMarketPlace.Api.Extensions;
using EtsyMarketPlace.Api.Hosting;

AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true);
builder.WebHost.UseApiDefaultUrlIfMissing(builder.Configuration);

// Modüler DI bileşimi (Clean Architecture + Güvenlik + Kalıcılık + Uygulama Servisleri)
builder.Services.AddApiControllersAndVersioning();
builder.Services.AddApiSecurityServices(builder.Configuration, builder.Environment);
var persistenceContext = builder.Services.AddApiPersistenceServices(builder.Configuration);
builder.Services.AddApiApplicationServices(builder.Configuration, persistenceContext);
builder.Services.AddApiSwaggerDocumentation();

var app = builder.Build();

await app.InitializePostgreSqlSchemaIfEnabledAsync(persistenceContext.PostgreSqlConnectionString);
app.UseApiRequestPipeline();

app.Run();

public partial class Program { }
