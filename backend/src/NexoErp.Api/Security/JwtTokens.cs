using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace NexoErp.Api.Security;

public sealed record UsuarioSesion(long Id, string Usuario, string Nombre, string Rol);

public sealed class JwtTokens
{
    private readonly string _secret;
    private readonly string _issuer;
    private readonly string _audience;
    private readonly int _horas;

    public JwtTokens(IConfiguration configuracion)
    {
        _secret = configuracion["Jwt:Secret"] ?? "nexo-erp-demo-secret-cambiar-en-produccion-2026";
        _issuer = configuracion["Jwt:Issuer"] ?? "NexoErp";
        _audience = configuracion["Jwt:Audience"] ?? "NexoErpFrontend";
        _horas = configuracion.GetValue("Jwt:Horas", 8);
    }

    public string Crear(UsuarioSesion usuario)
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, usuario.Id.ToString()),
            new Claim(ClaimTypes.Name, usuario.Usuario),
            new Claim("nombre", usuario.Nombre),
            new Claim(ClaimTypes.Role, usuario.Rol),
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

    public static TokenValidationParameters ParametrosValidacion(IConfiguration configuracion)
    {
        var secret = configuracion["Jwt:Secret"] ?? "nexo-erp-demo-secret-cambiar-en-produccion-2026";
        return new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = configuracion["Jwt:Issuer"] ?? "NexoErp",
            ValidateAudience = true,
            ValidAudience = configuracion["Jwt:Audience"] ?? "NexoErpFrontend",
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1),
        };
    }
}
