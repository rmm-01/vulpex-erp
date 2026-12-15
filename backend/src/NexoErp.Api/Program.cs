using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using NexoErp.Api.Data;
using NexoErp.Api.Endpoints;
using NexoErp.Api.Security;
using NexoErp.Api.Services;

var builder = WebApplication.CreateBuilder(args);
var configuracion = builder.Configuration;

var origenes = configuracion.GetSection("Erp:OrigenesPermitidos").Get<string[]>()
    ?? ["http://localhost:4200", "http://127.0.0.1:4200"];
builder.Services.AddCors(opciones =>
{
    opciones.AddDefaultPolicy(politica => politica.WithOrigins(origenes).AllowAnyHeader().AllowAnyMethod());
});

builder.Services.AddSingleton(sp =>
{
    var entorno = sp.GetRequiredService<IHostEnvironment>();
    var cfg = sp.GetRequiredService<IConfiguration>();
    var ruta = cfg["Erp:RutaBaseDatos"] ?? Path.Combine("data", "nexo-erp.db");
    if (!Path.IsPathRooted(ruta)) ruta = Path.Combine(entorno.ContentRootPath, ruta);
    return new ErpDatabase(ruta);
});

builder.Services.AddSingleton<JwtTokens>();
builder.Services.AddSingleton<AuditoriaService>();
builder.Services.AddSingleton<AuthService>();
builder.Services.AddSingleton<CatalogosService>();
builder.Services.AddSingleton<InventarioService>();
builder.Services.AddSingleton<VentasService>();
builder.Services.AddSingleton<ComprasService>();
builder.Services.AddSingleton<OperacionesService>();
builder.Services.AddSingleton<RrhhService>();
builder.Services.AddSingleton<ReportesService>();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(opciones =>
    {
        opciones.TokenValidationParameters = JwtTokens.ParametrosValidacion(configuracion);
        opciones.Events = new JwtBearerEvents
        {
            OnChallenge = async contexto =>
            {
                contexto.HandleResponse();
                contexto.Response.StatusCode = StatusCodes.Status401Unauthorized;
                contexto.Response.ContentType = "application/json";
                await contexto.Response.WriteAsync(JsonSerializer.Serialize(new { error = "no-autenticado", mensaje = "Token ausente o vencido." }));
            },
            OnForbidden = async contexto =>
            {
                contexto.Response.StatusCode = StatusCodes.Status403Forbidden;
                contexto.Response.ContentType = "application/json";
                await contexto.Response.WriteAsync(JsonSerializer.Serialize(new { error = "sin-permiso", mensaje = "No tienes permisos para esta operación." }));
            },
        };
    });

builder.Services.AddAuthorization(opciones =>
{
    void Politica(string nombre, params string[] roles) =>
        opciones.AddPolicy(nombre, politica => politica.RequireRole(roles));

    Politica("Admin", "ADMINISTRADOR");
    Politica("Comercial", "ADMINISTRADOR", "VENTAS");
    Politica("Logistica", "ADMINISTRADOR", "LOGISTICA");
    Politica("Almacen", "ADMINISTRADOR", "ALMACEN");
    Politica("CatalogoProductos", "ADMINISTRADOR", "ALMACEN", "LOGISTICA");
    Politica("Despacho", "ADMINISTRADOR", "VENTAS", "ALMACEN");
    Politica("Recepcion", "ADMINISTRADOR", "LOGISTICA", "ALMACEN");
    Politica("Rrhh", "ADMINISTRADOR", "RRHH");
    Politica("Operaciones", "ADMINISTRADOR", "OPERACIONES");
});

var app = builder.Build();

app.Use(async (contexto, siguiente) =>
{
    try
    {
        await siguiente();
    }
    catch (ErpException ex)
    {
        if (!contexto.Response.HasStarted)
        {
            contexto.Response.StatusCode = ex.Status;
            await contexto.Response.WriteAsJsonAsync(new { error = ex.Codigo, mensaje = ex.Message });
        }
    }
    catch (Exception ex) when (!contexto.Response.HasStarted)
    {
        app.Logger.LogError(ex, "Error no controlado");
        contexto.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await contexto.Response.WriteAsJsonAsync(new { error = "error-interno", mensaje = "Ocurrió un error interno." });
    }
});

app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapErpEndpoints();

var indexHtml = Path.Combine(app.Environment.ContentRootPath, "wwwroot", "index.html");
if (File.Exists(indexHtml)) app.MapFallbackToFile("index.html");

app.Run();

public partial class Program;
