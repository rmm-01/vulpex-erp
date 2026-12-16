using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace VulpexErp.Api.Security;

public sealed record UsuarioSesion(long Id, string Usuario, string Nombre, string Rol, int TokenVersion = 1);

public sealed class JwtTokens
{
    private const string SecretoDemo = "vulpex-erp-demo-secret-cambiar-en-produccion-2026";
    private readonly string _secret;
    private readonly string _issuer;
    private readonly string _audience;
    private readonly int _horas;

    public JwtTokens(IConfiguration configuracion, IHostEnvironment entorno)
    {
        _secret = ObtenerSecreto(configuracion, entorno);
        _issuer = configuracion["Jwt:Issuer"] ?? "VulpexErp";
        _audience = configuracion["Jwt:Audience"] ?? "VulpexErpFrontend";
        _horas = configuracion.GetValue("Jwt:Horas", 8);
    }

    public static string ObtenerSecreto(IConfiguration configuracion, IHostEnvironment entorno)
    {
        var variableEntorno = Environment.GetEnvironmentVariable("JWT_SECRET");
        var secret = !string.IsNullOrWhiteSpace(variableEntorno) ? variableEntorno : configuracion["Jwt:Secret"];
        if (string.IsNullOrWhiteSpace(secret) || secret.Length < 32)
        {
            throw new InvalidOperationException("Jwt:Secret (o variable JWT_SECRET) debe existir y tener al menos 32 caracteres.");
        }
        if (!entorno.IsDevelopment() && secret == SecretoDemo)
        {
            throw new InvalidOperationException("No se permite el secreto JWT de demostración fuera de Development. Configura JWT_SECRET.");
        }
        return secret;
    }

    public string Crear(UsuarioSesion usuario)
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, usuario.Id.ToString()),
            new Claim(ClaimTypes.Name, usuario.Usuario),
            new Claim("nombre", usuario.Nombre),
            new Claim(ClaimTypes.Role, usuario.Rol),
            new Claim("tv", usuario.TokenVersion.ToString()),
        };
        var clave = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_secret));
        var credenciales = new SigningCredentials(clave, SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: _issuer,
            audience: _audience,
            claims: claims,
            expires: DateTime.UtcNow.AddHours(_horas),
            signingCredentials: credenciales);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public static TokenValidationParameters ParametrosValidacion(IConfiguration configuracion, IHostEnvironment entorno)
    {
        var secret = ObtenerSecreto(configuracion, entorno);
        return new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = configuracion["Jwt:Issuer"] ?? "VulpexErp",
            ValidateAudience = true,
            ValidAudience = configuracion["Jwt:Audience"] ?? "VulpexErpFrontend",
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1),
        };
    }
}
