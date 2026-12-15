using VulpexErp.Api.Data;

namespace VulpexErp.Api.Security;

public sealed record RespuestaIdempotente(int Codigo, string? ContentType, byte[] Cuerpo);

/// <summary>
/// Guarda y recupera respuestas de operaciones mutantes identificadas por el header Idempotency-Key,
/// acotadas por usuario autenticado. Evita duplicados por doble clic o reintentos de red.
/// </summary>
public sealed class IdempotencyService
{
    private readonly ErpDatabase _db;

    public IdempotencyService(ErpDatabase db) => _db = db;

    public async Task<RespuestaIdempotente?> ObtenerAsync(string usuario, string clave, string endpoint)
    {
        var fila = await _db.QueryOneAsync(
            "SELECT endpoint, codigo, content_type AS contentType, cuerpo FROM idempotencia WHERE usuario = @u AND clave = @k",
            ("@u", usuario), ("@k", clave));
        if (fila is null) return null;
        var guardado = Convert.ToString(fila["endpoint"]);
        if (!string.Equals(guardado, endpoint, StringComparison.Ordinal))
        {
            throw ErpException.Conflicto("idempotency-conflict", "La clave de idempotencia ya se usó en otra operación.");
        }
        var cuerpo = fila["cuerpo"] as byte[] ?? [];
        return new RespuestaIdempotente(
            Convert.ToInt32(fila["codigo"]),
            fila["contentType"] is null or DBNull ? null : Convert.ToString(fila["contentType"]),
            cuerpo);
    }

    public async Task GuardarAsync(string usuario, string clave, string endpoint, int codigo, string? contentType, byte[] cuerpo)
    {
        await _db.ExecAsync("""
            INSERT OR IGNORE INTO idempotencia (usuario, clave, endpoint, codigo, content_type, cuerpo, creada_en)
            VALUES (@u, @k, @e, @c, @ct, @b, @f)
            """, ("@u", usuario), ("@k", clave), ("@e", endpoint), ("@c", codigo), ("@ct", contentType), ("@b", cuerpo), ("@f", DateTime.UtcNow.ToString("s")));
    }
}
