using System.Globalization;
using Microsoft.Data.Sqlite;
using VulpexErp.Api.Data;
using VulpexErp.Api.Models;
using VulpexErp.Api.Security;

namespace VulpexErp.Api.Services;

public sealed class InventarioService
{
    private readonly ErpDatabase _db;
    private readonly AuditoriaService _auditoria;

    public InventarioService(ErpDatabase db, AuditoriaService auditoria)
    {
        _db = db;
        _auditoria = auditoria;
    }

    public async Task<List<Dictionary<string, object?>>> ListarStockAsync(long? almacenId, string? q, int limite = 200, int desplazamiento = 0)
    {
        return await _db.QueryAsync("""
            SELECT s.id, s.producto_id AS productoId, p.codigo, p.nombre AS producto, p.categoria, p.unidad,
                   s.almacen_id AS almacenId, a.nombre AS almacen, s.cantidad, p.stock_minimo AS stockMinimo,
                   CASE WHEN s.cantidad < p.stock_minimo THEN 1 ELSE 0 END AS bajoMinimo,
                   COALESCE(NULLIF(s.costo_promedio, 0), p.costo) AS costoPromedio,
                   ROUND(s.cantidad * COALESCE(NULLIF(s.costo_promedio, 0), p.costo), 2) AS valorCosto,
                   p.costo, p.precio
            FROM stock s
            JOIN productos p ON p.id = s.producto_id
            JOIN almacenes a ON a.id = s.almacen_id
            WHERE (@almacenId IS NULL OR s.almacen_id = @almacenId)
              AND (@q = '%%' OR p.codigo LIKE @q OR p.nombre LIKE @q OR a.nombre LIKE @q)
            ORDER BY bajoMinimo DESC, p.nombre, a.nombre
            LIMIT @lim OFFSET @off
            """, ("@almacenId", almacenId), ("@q", $"%{(q ?? string.Empty).Trim()}%"),
            ("@lim", Math.Clamp(limite, 1, 500)), ("@off", Math.Max(0, desplazamiento)));
    }

    public async Task<List<Dictionary<string, object?>>> ListarMovimientosAsync(long? productoId, long? almacenId, int limite, int desplazamiento = 0)
    {
        limite = Math.Clamp(limite, 1, 500);
        return await _db.QueryAsync("""
            SELECT m.id, m.fecha, m.producto_id AS productoId, p.codigo, p.nombre AS producto,
                   m.almacen_id AS almacenId, a.nombre AS almacen, m.tipo, m.cantidad,
                   m.costo_unitario AS costoUnitario, m.motivo, m.referencia, u.usuario
            FROM movimientos_stock m
            JOIN productos p ON p.id = m.producto_id
            JOIN almacenes a ON a.id = m.almacen_id
            LEFT JOIN usuarios u ON u.id = m.usuario_id
            WHERE (@productoId IS NULL OR m.producto_id = @productoId)
              AND (@almacenId IS NULL OR m.almacen_id = @almacenId)
            ORDER BY m.id DESC
            LIMIT @lim OFFSET @off
            """, ("@productoId", productoId), ("@almacenId", almacenId), ("@lim", limite), ("@off", Math.Max(0, desplazamiento)));
    }

    public async Task<Dictionary<string, object?>> RegistrarMovimientoAsync(MovimientoRequest p, long usuarioId, string usuario)
    {
        var tipo = p.Tipo?.Trim().ToLowerInvariant();
        if (tipo is not ("entrada" or "salida" or "ajuste"))
            throw ErpException.Invalido("tipo-invalido", "Tipo de movimiento inválido (entrada, salida o ajuste).");
        if (tipo is "entrada" or "salida" && p.Cantidad <= 0)
            throw ErpException.Invalido("cantidad-invalida", "La cantidad debe ser mayor a cero.");
        if (tipo == "ajuste" && p.Cantidad < 0)
            throw ErpException.Invalido("cantidad-invalida", "La cantidad ajustada no puede ser negativa.");
        if (string.IsNullOrWhiteSpace(p.Motivo))
            throw ErpException.Invalido("motivo-requerido", "El motivo del movimiento es obligatorio.");

        await using var conexion = _db.Abrir();
        using var tx = _db.IniciarTransaccion(conexion);
        var producto = await _db.QueryOneAsync(conexion, tx, "SELECT id, nombre, costo FROM productos WHERE id = @p", ("@p", p.ProductoId))
            ?? throw ErpException.NoEncontrado("Producto no encontrado.");
        _ = await _db.QueryOneAsync(conexion, tx, "SELECT id FROM almacenes WHERE id = @a", ("@a", p.AlmacenId))
            ?? throw ErpException.NoEncontrado("Almacén no encontrado.");

        var costo = Math.Round(p.CostoUnitario ?? Convert.ToDecimal(producto["costo"], CultureInfo.InvariantCulture), 2, MidpointRounding.AwayFromZero);
        var referencia = string.IsNullOrWhiteSpace(p.Referencia) ? "MANUAL" : p.Referencia.Trim();

        if (tipo == "entrada")
        {
            await StockHelper.EntradaAsync(_db, conexion, tx, p.ProductoId, p.AlmacenId, p.Cantidad, costo, p.Motivo.Trim(), referencia, usuarioId);
        }
        else if (tipo == "salida")
        {
            var error = await StockHelper.SalidaAsync(_db, conexion, tx, p.ProductoId, p.AlmacenId, p.Cantidad, "salida", p.Motivo.Trim(), referencia, usuarioId, costo);
            if (error is not null) throw ErpException.Conflicto("stock-insuficiente", error);
        }
        else
        {
            var fila = await _db.QueryOneAsync(conexion, tx, "SELECT cantidad FROM stock WHERE producto_id = @p AND almacen_id = @a", ("@p", p.ProductoId), ("@a", p.AlmacenId));
            var actual = fila is null ? 0m : Convert.ToDecimal(fila["cantidad"], CultureInfo.InvariantCulture);
            var delta = p.Cantidad - actual;
            if (delta > 0)
                await StockHelper.EntradaAsync(_db, conexion, tx, p.ProductoId, p.AlmacenId, delta, costo, p.Motivo.Trim(), referencia, usuarioId);
            else if (delta < 0)
                await StockHelper.SalidaAsync(_db, conexion, tx, p.ProductoId, p.AlmacenId, -delta, "ajuste", p.Motivo.Trim(), referencia, usuarioId, costo);
        }

        await _auditoria.RegistrarEnTransaccionAsync(conexion, tx, usuarioId, usuario, "MOVIMIENTO", "stock", p.ProductoId.ToString(), $"{tipo} {p.Cantidad} de {producto["nombre"]}");
        tx.Commit();
        return (await _db.QueryOneAsync("""
            SELECT m.id, m.fecha, m.tipo, m.cantidad, m.motivo, m.referencia, p.nombre AS producto, a.nombre AS almacen
            FROM movimientos_stock m
            JOIN productos p ON p.id = m.producto_id
            JOIN almacenes a ON a.id = m.almacen_id
            ORDER BY m.id DESC LIMIT 1
            """)) ?? new Dictionary<string, object?>();
    }

    public async Task<Dictionary<string, object?>> TransferirAsync(TransferenciaRequest p, long usuarioId, string usuario)
    {
        if (p.Cantidad <= 0) throw ErpException.Invalido("cantidad-invalida", "La cantidad debe ser mayor a cero.");
        if (p.AlmacenOrigenId == p.AlmacenDestinoId) throw ErpException.Invalido("almacenes-iguales", "El almacén de origen y destino deben ser distintos.");
        if (string.IsNullOrWhiteSpace(p.Motivo)) throw ErpException.Invalido("motivo-requerido", "El motivo de la transferencia es obligatorio.");

        await using var conexion = _db.Abrir();
        using var tx = _db.IniciarTransaccion(conexion);
        var producto = await _db.QueryOneAsync(conexion, tx, "SELECT id, nombre, costo FROM productos WHERE id = @p", ("@p", p.ProductoId))
            ?? throw ErpException.NoEncontrado("Producto no encontrado.");
        _ = await _db.QueryOneAsync(conexion, tx, "SELECT id FROM almacenes WHERE id = @a", ("@a", p.AlmacenDestinoId))
            ?? throw ErpException.NoEncontrado("Almacén destino no encontrado.");
        var referencia = $"TRF-{DateTime.UtcNow:yyyyMMddHHmmss}";
        var stockOrigen = await _db.QueryOneAsync(conexion, tx, "SELECT costo_promedio FROM stock WHERE producto_id = @p AND almacen_id = @a",
            ("@p", p.ProductoId), ("@a", p.AlmacenOrigenId));
        var costo = stockOrigen is not null && Convert.ToDecimal(stockOrigen["costo_promedio"], CultureInfo.InvariantCulture) > 0
            ? Convert.ToDecimal(stockOrigen["costo_promedio"], CultureInfo.InvariantCulture)
            : Convert.ToDecimal(producto["costo"], CultureInfo.InvariantCulture);

        var error = await StockHelper.SalidaAsync(_db, conexion, tx, p.ProductoId, p.AlmacenOrigenId, p.Cantidad, "transferencia_salida", p.Motivo.Trim(), referencia, usuarioId, costo);
        if (error is not null) throw ErpException.Conflicto("stock-insuficiente", error);
        await StockHelper.EntradaAsync(_db, conexion, tx, p.ProductoId, p.AlmacenDestinoId, p.Cantidad, costo, p.Motivo.Trim(), referencia, usuarioId);
        await _auditoria.RegistrarEnTransaccionAsync(conexion, tx, usuarioId, usuario, "TRANSFERENCIA", "stock", p.ProductoId.ToString(), $"{p.Cantidad} de {producto["nombre"]}");
        tx.Commit();
        return new Dictionary<string, object?> { ["ok"] = true, ["referencia"] = referencia };
    }
}

internal static class StockHelper
{
    public static async Task EntradaAsync(ErpDatabase db, SqliteConnection conexion, SqliteTransaction tx, long productoId, long almacenId, decimal cantidad, decimal costo, string motivo, string referencia, long? usuarioId)
    {
        // Upsert atómico con costo promedio ponderado por almacén.
        await db.ExecAsync(conexion, tx, """
            INSERT INTO stock (producto_id, almacen_id, cantidad, costo_promedio) VALUES (@p, @a, @c, @costo)
            ON CONFLICT(producto_id, almacen_id) DO UPDATE SET
                cantidad = stock.cantidad + excluded.cantidad,
                costo_promedio = CASE
                    WHEN stock.cantidad + excluded.cantidad > 0 THEN ROUND(
                        (stock.cantidad * stock.costo_promedio + excluded.cantidad * excluded.costo_promedio)
                        / (stock.cantidad + excluded.cantidad), 4)
                    ELSE excluded.costo_promedio
                END
            """, ("@p", productoId), ("@a", almacenId), ("@c", cantidad), ("@costo", costo));
        await db.ExecAsync(conexion, tx, """
            INSERT INTO movimientos_stock (fecha, producto_id, almacen_id, tipo, cantidad, costo_unitario, motivo, referencia, usuario_id)
            VALUES (@f, @p, @a, 'entrada', @c, @costo, @m, @ref, @u)
            """, ("@f", DateTime.UtcNow.ToString("s")), ("@p", productoId), ("@a", almacenId), ("@c", cantidad), ("@costo", costo), ("@m", motivo), ("@ref", referencia), ("@u", usuarioId));
    }

    public static async Task<string?> SalidaAsync(ErpDatabase db, SqliteConnection conexion, SqliteTransaction tx, long productoId, long almacenId, decimal cantidad, string tipo, string motivo, string referencia, long? usuarioId, decimal costo)
    {
        var producto = await db.QueryOneAsync(conexion, tx, "SELECT nombre FROM productos WHERE id = @p", ("@p", productoId))
            ?? throw ErpException.NoEncontrado("Producto no encontrado.");
        var stock = await db.QueryOneAsync(conexion, tx, "SELECT cantidad, costo_promedio FROM stock WHERE producto_id = @p AND almacen_id = @a", ("@p", productoId), ("@a", almacenId));
        var actual = stock is null ? 0m : Convert.ToDecimal(stock["cantidad"], CultureInfo.InvariantCulture);
        if (stock is null || actual < cantidad)
            return $"Stock insuficiente para {producto["nombre"]}: disponible {actual:0.##}, requerido {cantidad:0.##}.";
        // Descuento condicional atómico: la base solo resta si hay saldo suficiente.
        var filasAfectadas = await db.ExecAsync(conexion, tx, """
            UPDATE stock SET cantidad = cantidad - @c
            WHERE producto_id = @p AND almacen_id = @a AND cantidad >= @c
            """, ("@c", cantidad), ("@p", productoId), ("@a", almacenId));
        if (filasAfectadas == 0)
            return $"Stock insuficiente para {producto["nombre"]}: disponible {actual:0.##}, requerido {cantidad:0.##}.";
        var costoPromedio = Convert.ToDecimal(stock["costo_promedio"], CultureInfo.InvariantCulture);
        var costoSalida = Math.Round(costoPromedio > 0 ? costoPromedio : costo, 4, MidpointRounding.AwayFromZero);
        await db.ExecAsync(conexion, tx, """
            INSERT INTO movimientos_stock (fecha, producto_id, almacen_id, tipo, cantidad, costo_unitario, motivo, referencia, usuario_id)
            VALUES (@f, @p, @a, @t, @c, @costo, @m, @ref, @u)
            """, ("@f", DateTime.UtcNow.ToString("s")), ("@p", productoId), ("@a", almacenId), ("@t", tipo), ("@c", cantidad), ("@costo", costoSalida), ("@m", motivo), ("@ref", referencia), ("@u", usuarioId));
        return null;
    }
}
