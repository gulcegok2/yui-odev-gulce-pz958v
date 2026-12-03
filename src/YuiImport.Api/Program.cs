using Microsoft.AspNetCore.Http.Features;
using Serilog;
using YuiImport.Api.Extensions;
using YuiImport.Application;
using YuiImport.Infrastructure;

var builder = WebApplication.CreateBuilder(args);
builder.Host.UseSerilog((context, configuration) =>
    configuration.ReadFrom.Configuration(context.Configuration).WriteTo.Console());

var maxUploadBytes = builder.Configuration.GetValue<long?>("Import:MaxUploadBytes") ?? 268_435_456;
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = maxUploadBytes);
builder.Services.Configure<FormOptions>(options => options.MultipartBodyLengthLimit = maxUploadBytes);
builder.Services.AddProblemDetails();
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration);

var app = builder.Build();
app.UseYuiImportPipeline();
app.Run();

public partial class Program;
