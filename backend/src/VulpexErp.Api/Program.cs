using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using VulpexErp.Api.Data;
using VulpexErp.Api.Endpoints;
using VulpexErp.Api.Security;
using VulpexErp.Api.Services;

var builder = WebApplication.CreateBuilder(args);
QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
var configuracion = builder.Configuration;
// Falla al arrancar si el secreto JWT falta o es el de demo fuera de Development.
JwtTokens.ObtenerSecreto(configuracion, builder.Environment);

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
    var ruta = cfg["Erp:RutaBaseDatos"] ?? Path.Combine("data", "vulpex-erp.db");
    if (!Path.IsPathRooted(ruta)) ruta = Path.Combine(entorno.ContentRootPath, ruta);
    return new ErpDatabase(ruta);
});

builder.Services.AddSingleton<JwtTokens>();
builder.Services.AddSingleton<LoginRateLimiter>();
builder.Services.AddSingleton<IdempotencyService>();
builder.Services.AddSingleton<AuditoriaService>();
builder.Services.AddSingleton<AuthService>();
builder.Services.AddSingleton<CatalogosService>();
builder.Services.AddSingleton<InventarioService>();
builder.Services.AddSingleton<VentasService>();
builder.Services.AddSingleton<ComprasService>();
builder.Services.AddSingleton<OperacionesService>();
builder.Services.AddSingleton<OperacionesExtraService>();
builder.Services.AddSingleton<ManufacturaService>();
builder.Services.AddSingleton<SunatService>();
builder.Services.AddSingleton<FinanzasService>();
builder.Services.AddSingleton<RrhhService>();
builder.Services.AddSingleton<ReportesService>();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(opciones =>
    {
        opciones.TokenValidationParameters = JwtTokens.ParametrosValidacion(configuracion, builder.Environment);
        opciones.Events = new JwtBearerEvents
        {
            OnTokenValidated = async contexto =>
            {
                var idClaim = contexto.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
                var tvClaim = contexto.Principal?.FindFirstValue("tv");
                if (!long.TryParse(idClaim, out var usuarioId) || !int.TryParse(tvClaim, out var versionToken))
                {
                    contexto.Fail("token-invalido");
                    return;
                }
                var db = contexto.HttpContext.RequestServices.GetRequiredService<ErpDatabase>();
                var usuario = await db.QueryOneAsync(
                    "SELECT activo, token_version AS tokenVersion FROM usuarios WHERE id = @id", ("@id", usuarioId));
                if (usuario is null
                    || Convert.ToInt64(usuario["activo"]) != 1
                    || Convert.ToInt32(usuario["tokenVersion"]) != versionToken)
                {
                    contexto.Fail("token-revocado");
                }
            },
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

builder.Services.AddOpenApi();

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
    Politica("Finanzas", "ADMINISTRADOR", "VENTAS", "LOGISTICA", "GERENCIA");
    Politica("Aprobacion", "ADMINISTRADOR", "GERENCIA");
});

var app = builder.Build();

app.Use(async (contexto, siguiente) =>
{
    contexto.Response.Headers.XContentTypeOptions = "nosniff";
    contexto.Response.Headers.XFrameOptions = "DENY";
    contexto.Response.Headers["Referrer-Policy"] = "no-referrer";
    contexto.Response.Headers.ContentSecurityPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; connect-src 'self'; base-uri 'self'; frame-ancestors 'none'";
    await siguiente();
});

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
app.UseMiddleware<IdempotencyMiddleware>();
app.UseDefaultFiles();
app.UseStaticFiles();
app.MapOpenApi();
app.MapErpEndpoints();

var indexHtml = Path.Combine(app.Environment.ContentRootPath, "wwwroot", "index.html");
if (File.Exists(indexHtml)) app.MapFallbackToFile("index.html");

app.Run();

public partial class Program;
