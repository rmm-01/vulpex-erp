using System.Globalization;
using NexoErp.Api.Data;
using NexoErp.Api.Models;
using NexoErp.Api.Security;

namespace NexoErp.Api.Services;

public sealed class ComprasService
{
    private readonly ErpDatabase _db;
    private readonly AuditoriaService _auditoria;

    public ComprasService(ErpDatabase db, AuditoriaService auditoria)
    {
        _db = db;
        _auditoria = auditoria;
    }

    public async Task<List<Dictionary<string, object?>>> ListarOrdenesAsync(string? estado, string? q, int limite = 200, int desplazamiento = 0)
    {
        return await _db.QueryAsync("""
            SELECT o.id, o.numero, o.proveedor_id AS proveedorId, pr.nombre AS proveedor, o.fecha, o.estado,
                   o.moneda, o.subtotal, o.igv, o.total, o.observacion, u.usuario AS creadoPor,
                   (SELECT COUNT(*) FROM ordenes_compra_lineas l WHERE l.orden_id = o.id) AS cantidadLineas
            FROM ordenes_compra o
            JOIN proveedores pr ON pr.id = o.proveedor_id
            LEFT JOIN usuarios u ON u.id = o.usuario_id
            WHERE (@estado IS NULL OR o.estado = @estado)
              AND (@q = '%%' OR o.numero LIKE @q OR pr.nombre LIKE @q)
            ORDER BY o.fecha DESC, o.id DESC
            LIMIT @lim OFFSET @off
            """, ("@estado", string.IsNullOrWhiteSpace(estado) ? null : estado), ("@q", $"%{(q ?? string.Empty).Trim()}%"),
            ("@lim", Math.Clamp(limite, 1, 500)), ("@off", Math.Max(0, desplazamiento)));
    }

    public async Task<Dictionary<string, object?>> ObtenerOrdenAsync(long id)
    {
        var orden = await _db.QueryOneAsync("""
            SELECT o.id, o.numero, o.proveedor_id AS proveedorId, pr.nombre AS proveedor, pr.ruc AS proveedorRuc,
                   o.fecha, o.estado, o.moneda, o.subtotal, o.igv, o.total, o.observacion, u.usuario AS creadoPor
            FROM ordenes_compra o
            JOIN proveedores pr ON pr.id = o.proveedor_id
            LEFT JOIN usuarios u ON u.id = o.usuario_id
            WHERE o.id = @id
            """, ("@id", id)) ?? throw ErpException.NoEncontrado("Orden de compra no encontrada.");
        orden["lineas"] = await _db.QueryAsync("""
            SELECT l.id, l.producto_id AS productoId, p.codigo, p.nombre AS producto, p.unidad,
                   l.cantidad, l.costo_unitario AS costoUnitario, l.subtotal
            FROM ordenes_compra_lineas l JOIN productos p ON p.id = l.producto_id
            WHERE l.orden_id = @id ORDER BY l.id
            """, ("@id", id));
        return orden;
    }

    public async Task<Dictionary<string, object?>> CrearOrdenAsync(OrdenCompraRequest p, long usuarioId, string usuario)
    {
        if (p.Lineas is null || p.Lineas.Count == 0) throw ErpException.Invalido("lineas-requeridas", "La orden debe tener al menos una línea.");
        await using var conexion = _db.Abrir();
        using var tx = _db.IniciarTransaccion(conexion);
        var proveedor = await _db.QueryOneAsync(conexion, tx, "SELECT id, nombre FROM proveedores WHERE id = @id", ("@id", p.ProveedorId))
            ?? throw ErpException.NoEncontrado("Proveedor no encontrado.");
        var lineas = new List<(long ProductoId, decimal Cantidad, decimal Costo, decimal Subtotal)>();
        foreach (var linea in p.Lineas)
        {
            if (linea.Cantidad <= 0) throw ErpException.Invalido("cantidad-invalida", "Las cantidades deben ser mayores a cero.");
            var producto = await _db.QueryOneAsync(conexion, tx, "SELECT id, costo FROM productos WHERE id = @id", ("@id", linea.ProductoId))
                ?? throw ErpException.NoEncontrado($"Producto {linea.ProductoId} no encontrado.");
            var costo = Math.Round(linea.CostoUnitario ?? Convert.ToDecimal(producto["costo"], CultureInfo.InvariantCulture), 2, MidpointRounding.AwayFromZero);
            if (costo < 0) throw ErpException.Invalido("costo-invalido", "El costo unitario no puede ser negativo.");
            lineas.Add((linea.ProductoId, linea.Cantidad, costo, Math.Round(linea.Cantidad * costo, 2, MidpointRounding.AwayFromZero)));
        }
        var subtotal = Math.Round(lineas.Sum(l => l.Subtotal), 2, MidpointRounding.AwayFromZero);
        var igv = Math.Round(subtotal * 0.18m, 2, MidpointRounding.AwayFromZero);
        var total = Math.Round(subtotal + igv, 2, MidpointRounding.AwayFromZero);
        var secuencia = await _db.SiguienteSecuenciaAsync(conexion, tx, "ordenes_compra");
        var numero = $"OC-{secuencia:0000}";
        var id = await _db.ScalarLongAsync(conexion, tx, """
            INSERT INTO ordenes_compra (numero, proveedor_id, fecha, estado, moneda, subtotal, igv, total, usuario_id, observacion)
            VALUES (@num, @prov, @f, 'pendiente', 'USD', @sub, @igv, @tot, @u, @obs) RETURNING id
            """, ("@num", numero), ("@prov", p.ProveedorId), ("@f", DateTime.UtcNow.ToString("yyyy-MM-dd")), ("@sub", subtotal), ("@igv", igv), ("@tot", total), ("@u", usuarioId), ("@obs", p.Observacion));
        foreach (var l in lineas)
        {
            await _db.ExecAsync(conexion, tx, """
                INSERT INTO ordenes_compra_lineas (orden_id, producto_id, cantidad, costo_unitario, subtotal)
                VALUES (@ord, @prod, @cant, @costo, @sub)
                """, ("@ord", id), ("@prod", l.ProductoId), ("@cant", l.Cantidad), ("@costo", l.Costo), ("@sub", l.Subtotal));
        }
        await _auditoria.RegistrarEnTransaccionAsync(conexion, tx, usuarioId, usuario, "CREAR", "ordenes_compra", id.ToString(), $"{numero} para {proveedor["nombre"]}");
        tx.Commit();
        return await ObtenerOrdenAsync(id);
    }

    public async Task<Dictionary<string, object?>> RecibirOrdenAsync(long id, long? almacenId, long usuarioId, string usuario)
    {
        await using var conexion = _db.Abrir();
        using var tx = _db.IniciarTransaccion(conexion);
        var orden = await _db.QueryOneAsync(conexion, tx, "SELECT id, numero, estado FROM ordenes_compra WHERE id = @id", ("@id", id))
            ?? throw ErpException.NoEncontrado("Orden de compra no encontrada.");
        if (Convert.ToString(orden["estado"]) != "pendiente")
            throw ErpException.Conflicto("estado-invalido", "Solo se puede recibir una orden pendiente.");
        var almacen = almacenId ?? await _db.ScalarLongAsync(conexion, tx, "SELECT id FROM almacenes ORDER BY id LIMIT 1");
        var lineas = await _db.QueryAsync(conexion, tx, "SELECT producto_id AS productoId, cantidad, costo_unitario AS costo FROM ordenes_compra_lineas WHERE orden_id = @id", ("@id", id));
        foreach (var linea in lineas)
        {
            await StockHelper.EntradaAsync(_db, conexion, tx,
                Convert.ToInt64(linea["productoId"]), almacen, Convert.ToDecimal(linea["cantidad"], CultureInfo.InvariantCulture),
                Convert.ToDecimal(linea["costo"], CultureInfo.InvariantCulture), $"Recepción {orden["numero"]}", Convert.ToString(orden["numero"])!, usuarioId);
        }
        await _db.ExecAsync(conexion, tx, "UPDATE ordenes_compra SET estado = 'recibida' WHERE id = @id", ("@id", id));
        await _auditoria.RegistrarEnTransaccionAsync(conexion, tx, usuarioId, usuario, "RECIBIR", "ordenes_compra", id.ToString(), Convert.ToString(orden["numero"]) ?? string.Empty);
        tx.Commit();
        return await ObtenerOrdenAsync(id);
    }

    public async Task<Dictionary<string, object?>> AnularOrdenAsync(long id, long usuarioId, string usuario)
    {
        await using var conexion = _db.Abrir();
        using var tx = _db.IniciarTransaccion(conexion);
        var orden = await _db.QueryOneAsync(conexion, tx, "SELECT id, numero, estado FROM ordenes_compra WHERE id = @id", ("@id", id))
            ?? throw ErpException.NoEncontrado("Orden de compra no encontrada.");
        if (Convert.ToString(orden["estado"]) != "pendiente")
            throw ErpException.Conflicto("estado-invalido", "Solo se puede anular una orden pendiente.");
        await _db.ExecAsync(conexion, tx, "UPDATE ordenes_compra SET estado = 'anulada' WHERE id = @id", ("@id", id));
        await _auditoria.RegistrarEnTransaccionAsync(conexion, tx, usuarioId, usuario, "ANULAR", "ordenes_compra", id.ToString(), Convert.ToString(orden["numero"]) ?? string.Empty);
        tx.Commit();
        return await ObtenerOrdenAsync(id);
    }
}
