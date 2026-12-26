using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using API;
using API.External;
using API.External.OAuth;
using API.Repositories;
using API.Services;
using API.Services.Auth;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using Scalar.AspNetCore;

DotNetEnv.Env.TraversePath().Load();

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi(options =>
{
    // .NET 10 defaults to 3.1; the web client is generated from a 3.0 document.
    options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_0;

    options.AddDocumentTransformer((document, context, ct) =>
    {
        document.Info.Title = "CloudCertify API";
        document.Info.Description = "CloudCertify API — a cloud certification quiz and exam prep platform.";
        document.Info.Version = "v1";
        (document.Servers ??= []).Add(new OpenApiServer
        {
            Url = "https://api-cloudcertify.snowye.dev",
            Description = "Production"
        });
        return Task.CompletedTask;
    });

    // .NET 10 publishes a nullable object or enum property as oneOf [null, $ref]. Put the null
    // back on the referenced schema, the shape the web client is generated from.
    options.AddDocumentTransformer((document, context, ct) =>
    {
        foreach (var schema in document.Components!.Schemas!.Values)
        {
            foreach (var (name, property) in schema.Properties?.ToList() ?? [])
            {
                if (property.OneOf?.OfType<OpenApiSchemaReference>().SingleOrDefault() is not { } reference) continue;
                ((OpenApiSchema)document.Components.Schemas[reference.Reference.Id!]).Type |= JsonSchemaType.Null;
                schema.Properties![name] = reference;
            }
        }
        return Task.CompletedTask;
    });

    // Confidence? would otherwise be published as "NullableOfConfidence", giving the generated
    // client a second name for a type that has one name on the wire.
    options.CreateSchemaReferenceId = info =>
    {
        var underlying = Nullable.GetUnderlyingType(info.Type);
        return underlying is { IsEnum: true }
            ? underlying.Name
            : Microsoft.AspNetCore.OpenApi.OpenApiOptions.CreateDefaultSchemaReferenceId(info);
    };

    options.AddSchemaTransformer((schema, context, ct) =>
    {
        // Unwrap Confidence? and friends: a nullable enum is not itself an enum, so without
        // this it escapes the transformer and ships as a bare integer, which then generates a
        // number-typed client field for what is a string on the wire. A $ref carries no
        // "nullable" in OpenAPI 3.0, so the nullability stays on the schema and the generated
        // type admits null — see NonNullable<Confidence> on the web side.
        var underlying = Nullable.GetUnderlyingType(context.JsonTypeInfo.Type);
        var type = underlying ?? context.JsonTypeInfo.Type;
        if (type.IsEnum)
        {
            schema.Type = JsonSchemaType.String;
            schema.Format = null;
            schema.Enum = Enum.GetNames(type)
                .Select(n => (JsonNode)JsonNamingPolicy.SnakeCaseLower.ConvertName(n))
                .ToList();
        }

        return Task.CompletedTask;
    });
});

// OpenAPI reads these options, not the controllers' own below: without Strict, .NET 10 publishes
// every number as "integer or string".
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict);

builder.Services.AddDbContext<ApplicationDbContext>(
    options => options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.AllowAnyOrigin()
            // .WithOrigins("https://cloudcertify.snowye.dev")
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(
            new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower));
    });

// Social login (ADR 0003): API-owned OAuth, self-issued 30-day HS256 JWT.
builder.Services.Configure<AuthSettings>(builder.Configuration.GetSection("Auth"));
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        var jwtSecret = builder.Configuration["Auth:JwtSecret"] ?? "";
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = UserTokenIssuer.Issuer,
            ValidateAudience = false,
            IssuerSigningKey = UserTokenIssuer.SymmetricKeyFor(jwtSecret),
        };
    });
builder.Services.AddAuthorization();
builder.Services.AddMemoryCache();
builder.Services.AddHttpClient<IOAuthProviderClient, GoogleOAuthClient>();
builder.Services.AddHttpClient<IOAuthProviderClient, GitHubOAuthClient>();
builder.Services.AddSingleton<OAuthStateStore>();
builder.Services.AddSingleton<UserTokenIssuer>();
builder.Services.AddScoped<SocialLoginService>();
builder.Services.AddScoped<IUserRepository, UserRepository>();

builder.Services.AddScoped<IQuizRepository, QuizRepository>();
builder.Services.AddScoped<IDrillRepository, DrillRepository>();
builder.Services.AddScoped<IQuestionRepository, QuestionRepository>();
builder.Services.AddScoped<ISubmissionRepository, SubmissionRepository>();
builder.Services.AddScoped<IReportRepository, ReportRepository>();

builder.Services.AddScoped<QuizCatalogSeeder>();
builder.Services.AddScoped<SubmissionGrader>();
builder.Services.AddScoped<QuizService>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<DrillService>();
builder.Services.AddScoped<ReportService>();
builder.Services.AddScoped<ProgressService>();

var app = builder.Build();

// Apply pending migrations on every boot. Seeding the quiz catalog is opt-in
// (Seeding:RunOnStartup): the question files are gitignored, so the deployed image has
// none and a startup seed there can only half-sync the catalog.
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    await db.Database.MigrateAsync();

    if (app.Configuration.GetValue<bool>("Seeding:RunOnStartup"))
    {
        var seeder = scope.ServiceProvider.GetRequiredService<QuizCatalogSeeder>();
        await seeder.SeedCatalog();
    }
}

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference("/docs", options =>
    {
        options.WithTitle("CloudCertify API");
    });
}
    
app.UseHttpsRedirection();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

app.Run();