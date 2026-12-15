using System.Globalization;
using VulpexErp.Api.Data;
using VulpexErp.Api.Models;
using VulpexErp.Api.Security;

namespace VulpexErp.Api.Services;

public sealed class OperacionesExtraService
{
    private readonly ErpDatabase _db;
    private readonly AuditoriaService _auditoria;

    public OperacionesExtraService(ErpDatabase db, AuditoriaService auditoria)
    {
        _db = db;
        _auditoria = auditoria;
    }

    public async Task<List<Dictionary<string, object?>>> ListarLotesAsync(bool? porVencer, string? q)
    {
        return await _db.QueryAsync("""
            SELECT l.id, l.codigo, l.producto_id AS productoId, p.codigo AS productoCodigo, p.nombre AS producto,
                   l.almacen_id AS almacenId, a.nombre AS almacen, l.cantidad,
                   l.costo_unitario AS costoUnitario, ROUND(l.cantidad * l.costo_unitario, 2) AS valor,
                   l.fecha_vencimiento AS fechaVencimiento, l.fecha_ingreso AS fechaIngreso,
                   CAST(julianday(l.fecha_vencimiento) - julianday('now') AS INTEGER) AS diasParaVencer,
                   CASE WHEN l.fecha_vencimiento IS NOT NULL AND date(l.fecha_vencimiento) <= date('now', '+30 days') THEN 1 ELSE 0 END AS porVencer
            FROM lotes l
            JOIN productos p ON p.id = l.producto_id
            JOIN almacenes a ON a.id = l.almacen_id
            WHERE (@porVencer IS NULL OR @porVencer = 0 OR (l.fecha_vencimiento IS NOT NULL AND date(l.fecha_vencimiento) <= date('now', '+30 days')))
              AND (@q = '%%' OR l.codigo LIKE @q OR p.nombre LIKE @q)
            ORDER BY porVencer DESC, l.fecha_vencimiento
            LIMIT 200
            """, ("@porVencer", porVencer is true ? 1 : 0), ("@q", $"%{(q ?? string.Empty).Trim()}%"));
    }

    public async Task<Dictionary<string, object?>> CrearLoteAsync(LoteRequest p, long actorId, string actor)
    {
        if (p.Cantidad is null or <= 0) throw ErpException.Invalido("cantidad-invalida", "La cantidad del lote debe ser mayor a cero.");
        if (p.CostoUnitario is < 0) throw ErpException.Invalido("costo-invalido", "El costo unitario no puede ser negativo.");
        var producto = await _db.QueryOneAsync("SELECT id, costo FROM productos WHERE id = @id", ("@id", p.ProductoId))
            ?? throw ErpException.NoEncontrado("Producto no encontrado.");
        _ = await _db.QueryOneAsync("SELECT id FROM almacenes WHERE id = @id", ("@id", p.AlmacenId))
            ?? throw ErpException.NoEncontrado("Almacén no encontrado.");
        var codigo = string.IsNullOrWhiteSpace(p.Codigo)
            ? $"L-{p.ProductoId}-{DateTime.UtcNow:yyyyMMddHHmmss}"
            : p.Codigo.Trim();
        var costo = Math.Round(p.CostoUnitario ?? Convert.ToDecimal(producto["costo"], CultureInfo.InvariantCulture), 2, MidpointRounding.AwayFromZero);
        var id = await _db.InsertarYObtenerIdAsync("""
            INSERT INTO lotes (producto_id, almacen_id, codigo, cantidad, costo_unitario, fecha_vencimiento, fecha_ingreso)
            VALUES (@p, @a, @c, @q, @co, @v, @f) RETURNING id
            """, ("@p", p.ProductoId), ("@a", p.AlmacenId), ("@c", codigo), ("@q", p.Cantidad!.Value), ("@co", costo),
            ("@v", string.IsNullOrWhiteSpace(p.FechaVencimiento) ? null : p.FechaVencimiento), ("@f", DateTime.UtcNow.ToString("yyyy-MM-dd")));
        await _auditoria.RegistrarAsync(actorId, actor, "CREAR", "lotes", id.ToString(), codigo);
        return (await _db.QueryOneAsync("""
            SELECT l.id, l.codigo, l.producto_id AS productoId, p.nombre AS producto, l.almacen_id AS almacenId,
                   a.nombre AS almacen, l.cantidad, l.costo_unitario AS costoUnitario, l.fecha_vencimiento AS fechaVencimiento
            FROM lotes l JOIN productos p ON p.id = l.producto_id JOIN almacenes a ON a.id = l.almacen_id WHERE l.id = @id
            """, ("@id", id)))!;
    }

    public async Task<List<Dictionary<string, object?>>> ListarEventosFlotaAsync(long? vehiculoId)
    {
        return await _db.QueryAsync("""
            SELECT e.id, e.vehiculo_id AS vehiculoId, v.placa, e.tipo, e.fecha, e.detalle,
                   e.galones, e.importe, e.horometro, e.conforme, u.usuario
            FROM flota_eventos e JOIN vehiculos v ON v.id = e.vehiculo_id LEFT JOIN usuarios u ON u.id = e.usuario_id
            WHERE (@vehiculoId IS NULL OR e.vehiculo_id = @vehiculoId)
            ORDER BY e.id DESC LIMIT 200
            """, ("@vehiculoId", vehiculoId));
    }

    public async Task<Dictionary<string, object?>> CrearEventoFlotaAsync(FlotaEventoRequest p, long actorId, string actor)
    {
        var tipo = p.Tipo?.Trim().ToLowerInvariant();
        if (tipo is not ("checklist" or "combustible" or "horometro"))
            throw ErpException.Invalido("tipo-invalido", "Tipo de evento inválido (checklist, combustible o horometro).");
        _ = await _db.QueryOneAsync("SELECT id FROM vehiculos WHERE id = @id", ("@id", p.VehiculoId))
            ?? throw ErpException.NoEncontrado("Vehículo no encontrado.");
        if (tipo == "combustible" && (p.Galones is null or <= 0 || p.Importe is < 0))
            throw ErpException.Invalido("datos-invalidos", "El combustible requiere galones (> 0) e importe válido.");
        if (tipo == "horometro" && p.Horometro is null or < 0)
            throw ErpException.Invalido("datos-invalidos", "El registro de horómetro requiere un valor no negativo.");
        var importe = Math.Round(p.Importe ?? 0, 2, MidpointRounding.AwayFromZero);
        await using var conexion = _db.Abrir();
        using var tx = _db.IniciarTransaccion(conexion);
        var id = await _db.ScalarLongAsync(conexion, tx, """
            INSERT INTO flota_eventos (vehiculo_id, tipo, fecha, detalle, galones, importe, horometro, conforme, usuario_id)
            VALUES (@v, @t, @f, @d, @g, @i, @h, @c, @u) RETURNING id
            """, ("@v", p.VehiculoId), ("@t", tipo), ("@f", DateTime.UtcNow.ToString("yyyy-MM-dd")), ("@d", p.Detalle),
            ("@g", p.Galones), ("@i", importe), ("@h", p.Horometro), ("@c", p.Conforme == false ? 0 : 1), ("@u", actorId));
        if (p.Horometro is not null)
        {
            await _db.ExecAsync(conexion, tx, "UPDATE vehiculos SET horometro = MAX(horometro, @h) WHERE id = @v", ("@h", p.Horometro.Value), ("@v", p.VehiculoId));
        }
        await _auditoria.RegistrarEnTransaccionAsync(conexion, tx, actorId, actor, "EVENTO", "flota", p.VehiculoId.ToString(), $"{tipo} {p.Detalle ?? ""}".Trim());
        tx.Commit();
        return (await _db.QueryOneAsync("""
            SELECT e.id, e.vehiculo_id AS vehiculoId, v.placa, e.tipo, e.fecha, e.detalle, e.galones, e.importe, e.horometro, e.conforme
            FROM flota_eventos e JOIN vehiculos v ON v.id = e.vehiculo_id WHERE e.id = @id
            """, ("@id", id)))!;
    }
}
