using System.Security.Claims;
using Microsoft.Data.Sqlite;
using VulpexErp.Api.Data;

namespace VulpexErp.Api.Services;

public static class ClaimsExtensions
{
    public static long UsuarioId(this ClaimsPrincipal principal) =>
        long.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;

    public static string NombreUsuario(this ClaimsPrincipal principal) =>
        principal.Identity?.Name ?? "sistema";
}

public sealed class AuditoriaService
{
    private readonly ErpDatabase _db;

    public AuditoriaService(ErpDatabase db) => _db = db;

    public async Task RegistrarAsync(long? usuarioId, string? usuario, string accion, string entidad, string? entidadId, string detalle)
    {
        await _db.ExecAsync(
            "INSERT INTO auditoria (fecha, usuario_id, usuario, accion, entidad, entidad_id, detalle) VALUES (@f, @u, @us, @a, @e, @ei, @d)",
            ("@f", DateTime.UtcNow.ToString("s")),
            ("@u", usuarioId),
            ("@us", usuario ?? "sistema"),
            ("@a", accion),
            ("@e", entidad),
            ("@ei", entidadId),
            ("@d", detalle));
    }

    /// <summary>Escribe la auditoría dentro de la misma transacción del cambio de negocio.</summary>
    public async Task RegistrarEnTransaccionAsync(SqliteConnection conexion, SqliteTransaction transaccion, long? usuarioId, string? usuario, string accion, string entidad, string? entidadId, string detalle)
    {
        await _db.ExecAsync(conexion, transaccion,
            "INSERT INTO auditoria (fecha, usuario_id, usuario, accion, entidad, entidad_id, detalle) VALUES (@f, @u, @us, @a, @e, @ei, @d)",
            ("@f", DateTime.UtcNow.ToString("s")),
            ("@u", usuarioId),
            ("@us", usuario ?? "sistema"),
            ("@a", accion),
            ("@e", entidad),
            ("@ei", entidadId),
            ("@d", detalle));
    }

    public async Task<List<Dictionary<string, object?>>> ListarAsync(string? entidad, int limite)
    {
        limite = Math.Clamp(limite, 1, 500);
        var filtro = string.IsNullOrWhiteSpace(entidad) ? "" : "WHERE entidad = @e";
        return await _db.QueryAsync($"""
            SELECT id, fecha, usuario_id AS usuarioId, usuario, accion, entidad, entidad_id AS entidadId, detalle
            FROM auditoria {filtro}
            ORDER BY id DESC LIMIT @lim
            """, ("@e", entidad), ("@lim", limite));
    }
}
