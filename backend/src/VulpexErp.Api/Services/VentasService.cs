using System.Globalization;
using VulpexErp.Api.Data;
using VulpexErp.Api.Models;
using VulpexErp.Api.Security;

namespace VulpexErp.Api.Services;

public sealed class VentasService
{
    private readonly ErpDatabase _db;
    private readonly AuditoriaService _auditoria;

    public VentasService(ErpDatabase db, AuditoriaService auditoria)
    {
        _db = db;
        _auditoria = auditoria;
    }

    public async Task<List<Dictionary<string, object?>>> ListarPedidosAsync(string? estado, string? q, int limite = 200, int desplazamiento = 0)
    {
        return await _db.QueryAsync("""
            SELECT p.id, p.numero, p.cliente_id AS clienteId, c.nombre AS cliente, p.fecha, p.estado,
                   p.moneda, p.subtotal, p.igv, p.total, p.observacion, u.usuario AS creadoPor,
                   (SELECT COUNT(*) FROM pedidos_venta_lineas l WHERE l.pedido_id = p.id) AS cantidadLineas
            FROM pedidos_venta p
            JOIN clientes c ON c.id = p.cliente_id
            LEFT JOIN usuarios u ON u.id = p.usuario_id
            WHERE (@estado IS NULL OR p.estado = @estado)
              AND (@q = '%%' OR p.numero LIKE @q OR c.nombre LIKE @q)
            ORDER BY p.fecha DESC, p.id DESC
            LIMIT @lim OFFSET @off
            """, ("@estado", string.IsNullOrWhiteSpace(estado) ? null : estado), ("@q", $"%{(q ?? string.Empty).Trim()}%"),
            ("@lim", Math.Clamp(limite, 1, 500)), ("@off", Math.Max(0, desplazamiento)));
    }

    public async Task<Dictionary<string, object?>> ObtenerPedidoAsync(long id)
    {
        var pedido = await _db.QueryOneAsync("""
            SELECT p.id, p.numero, p.cliente_id AS clienteId, c.nombre AS cliente, c.documento AS clienteDocumento,
                   p.fecha, p.estado, p.moneda, p.subtotal, p.igv, p.total, p.observacion, u.usuario AS creadoPor
            FROM pedidos_venta p
            JOIN clientes c ON c.id = p.cliente_id
            LEFT JOIN usuarios u ON u.id = p.usuario_id
            WHERE p.id = @id
            """, ("@id", id)) ?? throw ErpException.NoEncontrado("Pedido no encontrado.");
        pedido["lineas"] = await _db.QueryAsync("""
            SELECT l.id, l.producto_id AS productoId, p.codigo, p.nombre AS producto, p.unidad,
                   l.cantidad, l.precio_unitario AS precioUnitario, l.subtotal
            FROM pedidos_venta_lineas l
            JOIN productos p ON p.id = l.producto_id
            WHERE l.pedido_id = @id ORDER BY l.id
            """, ("@id", id));
        pedido["comprobantes"] = await _db.QueryAsync("""
            SELECT id, tipo, serie, numero, fecha, total, estado
            FROM comprobantes WHERE pedido_id = @id ORDER BY id
            """, ("@id", id));
        return pedido;
    }

    public async Task<Dictionary<string, object?>> CrearPedidoAsync(PedidoRequest p, long usuarioId, string usuario)
    {
        if (p.Lineas is null || p.Lineas.Count == 0) throw ErpException.Invalido("lineas-requeridas", "El pedido debe tener al menos una línea.");
        await using var conexion = _db.Abrir();
        using var tx = _db.IniciarTransaccion(conexion);
        var cliente = await _db.QueryOneAsync(conexion, tx, "SELECT id, nombre FROM clientes WHERE id = @id", ("@id", p.ClienteId))
            ?? throw ErpException.NoEncontrado("Cliente no encontrado.");

        var lineas = new List<(long ProductoId, decimal Cantidad, decimal Precio, decimal Subtotal)>();
        foreach (var linea in p.Lineas)
        {
            if (linea.Cantidad <= 0) throw ErpException.Invalido("cantidad-invalida", "Las cantidades deben ser mayores a cero.");
            var producto = await _db.QueryOneAsync(conexion, tx, "SELECT id, nombre, precio FROM productos WHERE id = @id", ("@id", linea.ProductoId))
                ?? throw ErpException.NoEncontrado($"Producto {linea.ProductoId} no encontrado.");
            var precio = Math.Round(linea.PrecioUnitario ?? Convert.ToDecimal(producto["precio"], CultureInfo.InvariantCulture), 2, MidpointRounding.AwayFromZero);
            if (precio < 0) throw ErpException.Invalido("precio-invalido", "El precio unitario no puede ser negativo.");
            lineas.Add((linea.ProductoId, linea.Cantidad, precio, Math.Round(linea.Cantidad * precio, 2, MidpointRounding.AwayFromZero)));
        }

        var subtotal = Math.Round(lineas.Sum(l => l.Subtotal), 2, MidpointRounding.AwayFromZero);
        var igv = Math.Round(subtotal * 0.18m, 2, MidpointRounding.AwayFromZero);
        var total = Math.Round(subtotal + igv, 2, MidpointRounding.AwayFromZero);
        var secuencia = await _db.SiguienteSecuenciaAsync(conexion, tx, "pedidos_venta");
        var numero = $"PV-{secuencia:0000}";
        var id = await _db.ScalarLongAsync(conexion, tx, """
            INSERT INTO pedidos_venta (numero, cliente_id, fecha, estado, moneda, subtotal, igv, total, usuario_id, observacion)
            VALUES (@num, @cli, @f, 'borrador', 'USD', @sub, @igv, @tot, @u, @obs) RETURNING id
            """, ("@num", numero), ("@cli", p.ClienteId), ("@f", DateTime.UtcNow.ToString("yyyy-MM-dd")), ("@sub", subtotal), ("@igv", igv), ("@tot", total), ("@u", usuarioId), ("@obs", p.Observacion));
        foreach (var l in lineas)
        {
            await _db.ExecAsync(conexion, tx, """
                INSERT INTO pedidos_venta_lineas (pedido_id, producto_id, cantidad, precio_unitario, subtotal)
                VALUES (@ped, @prod, @cant, @precio, @sub)
                """, ("@ped", id), ("@prod", l.ProductoId), ("@cant", l.Cantidad), ("@precio", l.Precio), ("@sub", l.Subtotal));
        }
        await _auditoria.RegistrarEnTransaccionAsync(conexion, tx, usuarioId, usuario, "CREAR", "pedidos_venta", id.ToString(), $"{numero} para {cliente["nombre"]}");
        tx.Commit();
        return await ObtenerPedidoAsync(id);
    }

    public async Task<Dictionary<string, object?>> ConfirmarPedidoAsync(long id, long usuarioId, string usuario)
    {
        await using var conexion = _db.Abrir();
        using var tx = _db.IniciarTransaccion(conexion);
        var pedido = await _db.QueryOneAsync(conexion, tx, "SELECT id, numero, estado FROM pedidos_venta WHERE id = @id", ("@id", id))
            ?? throw ErpException.NoEncontrado("Pedido no encontrado.");
        if (Convert.ToString(pedido["estado"]) != "borrador")
            throw ErpException.Conflicto("estado-invalido", "Solo se puede confirmar un pedido en borrador.");
        await _db.ExecAsync(conexion, tx, "UPDATE pedidos_venta SET estado = 'confirmado' WHERE id = @id", ("@id", id));
        await _auditoria.RegistrarEnTransaccionAsync(conexion, tx, usuarioId, usuario, "CONFIRMAR", "pedidos_venta", id.ToString(), Convert.ToString(pedido["numero"]) ?? string.Empty);
        tx.Commit();
        return await ObtenerPedidoAsync(id);
    }

    public async Task<Dictionary<string, object?>> DespacharPedidoAsync(long id, long? almacenId, long usuarioId, string usuario)
    {
        await using var conexion = _db.Abrir();
        using var tx = _db.IniciarTransaccion(conexion);
        var pedido = await _db.QueryOneAsync(conexion, tx, "SELECT id, numero, estado FROM pedidos_venta WHERE id = @id", ("@id", id))
            ?? throw ErpException.NoEncontrado("Pedido no encontrado.");
        if (Convert.ToString(pedido["estado"]) != "confirmado")
            throw ErpException.Conflicto("estado-invalido", "Solo se puede despachar un pedido confirmado.");
        var almacen = almacenId ?? await _db.ScalarLongAsync(conexion, tx, "SELECT id FROM almacenes ORDER BY id LIMIT 1");
        if (almacen == 0) throw ErpException.Invalido("sin-almacenes", "No hay almacenes configurados.");
        var lineas = await _db.QueryAsync(conexion, tx, """
            SELECT l.producto_id AS productoId, l.cantidad, p.costo
            FROM pedidos_venta_lineas l JOIN productos p ON p.id = l.producto_id WHERE l.pedido_id = @id
            """, ("@id", id));
        foreach (var linea in lineas)
        {
            var error = await StockHelper.SalidaAsync(_db, conexion, tx,
                Convert.ToInt64(linea["productoId"]), almacen, Convert.ToDecimal(linea["cantidad"], CultureInfo.InvariantCulture),
                "salida", $"Despacho de pedido {pedido["numero"]}", Convert.ToString(pedido["numero"])!, usuarioId,
                Convert.ToDecimal(linea["costo"], CultureInfo.InvariantCulture));
            if (error is not null) throw ErpException.Conflicto("stock-insuficiente", error);
        }
        await _db.ExecAsync(conexion, tx, "UPDATE pedidos_venta SET estado = 'despachado' WHERE id = @id", ("@id", id));
        await _auditoria.RegistrarEnTransaccionAsync(conexion, tx, usuarioId, usuario, "DESPACHAR", "pedidos_venta", id.ToString(), Convert.ToString(pedido["numero"]) ?? string.Empty);
        tx.Commit();
        return await ObtenerPedidoAsync(id);
    }

    public async Task<Dictionary<string, object?>> AnularPedidoAsync(long id, long usuarioId, string usuario)
    {
        await using var conexion = _db.Abrir();
        using var tx = _db.IniciarTransaccion(conexion);
        var pedido = await _db.QueryOneAsync(conexion, tx, "SELECT id, numero, estado FROM pedidos_venta WHERE id = @id", ("@id", id))
            ?? throw ErpException.NoEncontrado("Pedido no encontrado.");
        if (Convert.ToString(pedido["estado"]) is "despachado" or "anulado")
            throw ErpException.Conflicto("estado-invalido", "No se puede anular un pedido despachado o ya anulado.");
        await _db.ExecAsync(conexion, tx, "UPDATE pedidos_venta SET estado = 'anulado' WHERE id = @id", ("@id", id));
        await _auditoria.RegistrarEnTransaccionAsync(conexion, tx, usuarioId, usuario, "ANULAR", "pedidos_venta", id.ToString(), Convert.ToString(pedido["numero"]) ?? string.Empty);
        tx.Commit();
        return await ObtenerPedidoAsync(id);
    }

    public async Task<List<Dictionary<string, object?>>> ListarComprobantesAsync(string? estado, string? tipo, string? q, int limite = 200, int desplazamiento = 0)
    {
        return await _db.QueryAsync("""
            SELECT co.id, co.tipo, co.serie, co.numero,
                   co.serie || '-' || printf('%08d', co.numero) AS numeroCompleto,
                   co.fecha, co.cliente_id AS clienteId, c.nombre AS cliente, c.documento AS clienteDocumento,
                   co.pedido_id AS pedidoId, pv.numero AS pedidoNumero, co.subtotal, co.igv, co.total, co.estado
            FROM comprobantes co
            JOIN clientes c ON c.id = co.cliente_id
            LEFT JOIN pedidos_venta pv ON pv.id = co.pedido_id
            WHERE (@estado IS NULL OR co.estado = @estado)
              AND (@tipo IS NULL OR co.tipo = @tipo)
              AND (@q = '%%' OR c.nombre LIKE @q OR co.serie LIKE @q)
            ORDER BY co.fecha DESC, co.id DESC
            LIMIT @lim OFFSET @off
            """, ("@estado", string.IsNullOrWhiteSpace(estado) ? null : estado), ("@tipo", string.IsNullOrWhiteSpace(tipo) ? null : tipo),
            ("@q", $"%{(q ?? string.Empty).Trim()}%"), ("@lim", Math.Clamp(limite, 1, 500)), ("@off", Math.Max(0, desplazamiento)));
    }

    public async Task<List<Dictionary<string, object?>>> ListarSeriesAsync() =>
        await _db.QueryAsync("SELECT tipo, serie, correlativo FROM series_comprobantes ORDER BY tipo");

    public async Task<Dictionary<string, object?>> EmitirComprobanteAsync(long pedidoId, string? tipoSolicitado, long usuarioId, string usuario)
    {
        var tipo = (tipoSolicitado ?? "factura").Trim().ToLowerInvariant();
        if (tipo is not ("factura" or "boleta")) throw ErpException.Invalido("tipo-invalido", "El tipo debe ser factura o boleta.");

        await using var conexion = _db.Abrir();
        using var tx = _db.IniciarTransaccion(conexion);
        var pedido = await _db.QueryOneAsync(conexion, tx, """
            SELECT p.id, p.numero, p.cliente_id AS clienteId, p.estado, p.subtotal, p.igv, p.total
            FROM pedidos_venta p WHERE p.id = @id
            """, ("@id", pedidoId)) ?? throw ErpException.NoEncontrado("Pedido no encontrado.");
        if (Convert.ToString(pedido["estado"]) != "despachado")
            throw ErpException.Conflicto("pedido-no-despachado", "Solo se puede facturar un pedido despachado.");
        var existente = await _db.QueryOneAsync(conexion, tx, "SELECT id FROM comprobantes WHERE pedido_id = @id AND estado = 'emitido'", ("@id", pedidoId));
        if (existente is not null) throw ErpException.Conflicto("pedido-facturado", "El pedido ya tiene un comprobante emitido.");
        var serie = await _db.QueryOneAsync(conexion, tx, "UPDATE series_comprobantes SET correlativo = correlativo + 1 WHERE tipo = @t RETURNING serie, correlativo", ("@t", tipo))
            ?? throw ErpException.NoEncontrado($"No existe serie configurada para {tipo}.");
        var numero = Convert.ToInt64(serie["correlativo"]);
        var fecha = DateTime.UtcNow.ToString("yyyy-MM-dd");
        var id = await _db.ScalarLongAsync(conexion, tx, """
            INSERT INTO comprobantes (tipo, serie, numero, fecha, cliente_id, pedido_id, subtotal, igv, total, estado, usuario_id)
            VALUES (@tipo, @serie, @num, @f, @cli, @ped, @sub, @igv, @tot, 'emitido', @u) RETURNING id
            """, ("@tipo", tipo), ("@serie", Convert.ToString(serie["serie"])), ("@num", numero), ("@f", fecha), ("@cli", pedido["clienteId"]),
            ("@ped", pedidoId), ("@sub", pedido["subtotal"]), ("@igv", pedido["igv"]), ("@tot", pedido["total"]), ("@u", usuarioId));
        await _auditoria.RegistrarEnTransaccionAsync(conexion, tx, usuarioId, usuario, "EMITIR", "comprobantes", id.ToString(), $"{tipo} {serie["serie"]}-{numero:00000000} para {pedido["numero"]}");
        tx.Commit();
        return (await _db.QueryOneAsync("""
            SELECT co.id, co.tipo, co.serie, co.numero,
                   co.serie || '-' || printf('%08d', co.numero) AS numeroCompleto,
                   co.fecha, co.cliente_id AS clienteId, c.nombre AS cliente, co.pedido_id AS pedidoId,
                   co.subtotal, co.igv, co.total, co.estado
            FROM comprobantes co JOIN clientes c ON c.id = co.cliente_id WHERE co.id = @id
            """, ("@id", id)))!;
    }

    public async Task<Dictionary<string, object?>> AnularComprobanteAsync(long id, long usuarioId, string usuario)
    {
        await using var conexion = _db.Abrir();
        using var tx = _db.IniciarTransaccion(conexion);
        var comprobante = await _db.QueryOneAsync(conexion, tx, "SELECT id, estado, serie, numero FROM comprobantes WHERE id = @id", ("@id", id))
            ?? throw ErpException.NoEncontrado("Comprobante no encontrado.");
        if (Convert.ToString(comprobante["estado"]) != "emitido")
            throw ErpException.Conflicto("estado-invalido", "El comprobante ya está anulado.");
        await _db.ExecAsync(conexion, tx, "UPDATE comprobantes SET estado = 'anulado' WHERE id = @id", ("@id", id));
        await _auditoria.RegistrarEnTransaccionAsync(conexion, tx, usuarioId, usuario, "ANULAR", "comprobantes", id.ToString(), $"{comprobante["serie"]}-{comprobante["numero"]}");
        tx.Commit();
        return (await _db.QueryOneAsync("""
            SELECT co.id, co.tipo, co.serie, co.numero,
                   co.serie || '-' || printf('%08d', co.numero) AS numeroCompleto,
                   co.fecha, co.cliente_id AS clienteId, c.nombre AS cliente, co.pedido_id AS pedidoId,
                   co.subtotal, co.igv, co.total, co.estado
            FROM comprobantes co JOIN clientes c ON c.id = co.cliente_id WHERE co.id = @id
            """, ("@id", id)))!;
    }

    public async Task<List<Dictionary<string, object?>>> ListarDevolucionesAsync(long? pedidoId) =>
        await _db.QueryAsync("""
            SELECT d.id, d.pedido_id AS pedidoId, pv.numero AS pedidoNumero, d.producto_id AS productoId,
                   p.nombre AS producto, d.cantidad, d.motivo, d.monto, d.fecha, u.usuario
            FROM devoluciones d
            JOIN pedidos_venta pv ON pv.id = d.pedido_id
            JOIN productos p ON p.id = d.producto_id
            LEFT JOIN usuarios u ON u.id = d.usuario_id
            WHERE (@pedidoId IS NULL OR d.pedido_id = @pedidoId)
            ORDER BY d.id DESC LIMIT 200
            """, ("@pedidoId", pedidoId));

    public async Task<Dictionary<string, object?>> DevolverPedidoAsync(long pedidoId, DevolucionRequest p, long usuarioId, string usuario)
    {
        if (p.Cantidad <= 0) throw ErpException.Invalido("cantidad-invalida", "La cantidad a devolver debe ser mayor a cero.");
        if (string.IsNullOrWhiteSpace(p.Motivo)) throw ErpException.Invalido("motivo-requerido", "El motivo de la devolución es obligatorio.");
        await using var conexion = _db.Abrir();
        using var tx = _db.IniciarTransaccion(conexion);
        var pedido = await _db.QueryOneAsync(conexion, tx, "SELECT id, numero, estado FROM pedidos_venta WHERE id = @id", ("@id", pedidoId))
            ?? throw ErpException.NoEncontrado("Pedido no encontrado.");
        if (Convert.ToString(pedido["estado"]) != "despachado")
            throw ErpException.Conflicto("estado-invalido", "Solo se puede devolver mercadería de un pedido despachado.");
        var linea = await _db.QueryOneAsync(conexion, tx, """
            SELECT l.producto_id AS productoId, l.cantidad, l.precio_unitario AS precio, p.costo, p.nombre
            FROM pedidos_venta_lineas l JOIN productos p ON p.id = l.producto_id
            WHERE l.pedido_id = @p AND l.producto_id = @prod LIMIT 1
            """, ("@p", pedidoId), ("@prod", p.ProductoId))
            ?? throw ErpException.Invalido("producto-no-en-pedido", "El producto no pertenece al pedido.");
        var yaDevuelto = await _db.QueryOneAsync(conexion, tx, "SELECT COALESCE(SUM(cantidad), 0) AS total FROM devoluciones WHERE pedido_id = @p AND producto_id = @prod",
            ("@p", pedidoId), ("@prod", p.ProductoId));
        var devuelto = Convert.ToDecimal(yaDevuelto?["total"] ?? 0, CultureInfo.InvariantCulture);
        if (p.Cantidad > Convert.ToDecimal(linea["cantidad"], CultureInfo.InvariantCulture) - devuelto)
            throw ErpException.Conflicto("cantidad-excedida", "La cantidad devuelta supera la cantidad despachada del producto.");
        var almacen = await _db.ScalarLongAsync(conexion, tx, "SELECT id FROM almacenes ORDER BY id LIMIT 1");
        var numeroPedido = Convert.ToString(pedido["numero"])!;
        var despacho = await _db.QueryOneAsync(conexion, tx, """
            SELECT costo_unitario FROM movimientos_stock
            WHERE referencia = @ref AND producto_id = @p AND tipo = 'salida'
            ORDER BY id DESC LIMIT 1
            """, ("@ref", numeroPedido), ("@p", p.ProductoId));
        var costo = despacho is not null
            ? Convert.ToDecimal(despacho["costo_unitario"], CultureInfo.InvariantCulture)
            : Convert.ToDecimal(linea["costo"], CultureInfo.InvariantCulture);
        await StockHelper.EntradaAsync(_db, conexion, tx, p.ProductoId, almacen, p.Cantidad, costo, $"Devolución pedido {numeroPedido}", numeroPedido, usuarioId);
        var monto = Math.Round(p.Cantidad * Convert.ToDecimal(linea["precio"], CultureInfo.InvariantCulture), 2, MidpointRounding.AwayFromZero);
        var id = await _db.ScalarLongAsync(conexion, tx, """
            INSERT INTO devoluciones (pedido_id, producto_id, cantidad, motivo, monto, fecha, usuario_id)
            VALUES (@p, @prod, @c, @m, @mo, @f, @u) RETURNING id
            """, ("@p", pedidoId), ("@prod", p.ProductoId), ("@c", p.Cantidad), ("@m", p.Motivo.Trim()), ("@mo", monto), ("@f", DateTime.UtcNow.ToString("yyyy-MM-dd")), ("@u", usuarioId));
        var comprobante = await _db.QueryOneAsync(conexion, tx, "SELECT id FROM comprobantes WHERE pedido_id = @p AND estado = 'emitido' ORDER BY id DESC LIMIT 1", ("@p", pedidoId));
        if (comprobante is not null)
        {
            await _db.ExecAsync(conexion, tx, """
                INSERT INTO notas_comprobante (comprobante_id, tipo, motivo, monto, fecha, usuario_id)
                VALUES (@c, 'credito', @m, @mo, @f, @u)
                """, ("@c", comprobante["id"]), ("@m", $"Devolución pedido {pedido["numero"]}: {p.Motivo.Trim()}"), ("@mo", monto), ("@f", DateTime.UtcNow.ToString("yyyy-MM-dd")), ("@u", usuarioId));
        }
        await _auditoria.RegistrarEnTransaccionAsync(conexion, tx, usuarioId, usuario, "DEVOLUCION", "pedidos_venta", pedidoId.ToString(), $"{p.Cantidad} de {linea["nombre"]}");
        tx.Commit();
        return (await _db.QueryOneAsync("""
            SELECT d.id, d.pedido_id AS pedidoId, pv.numero AS pedidoNumero, d.producto_id AS productoId,
                   p.nombre AS producto, d.cantidad, d.motivo, d.monto, d.fecha
            FROM devoluciones d JOIN pedidos_venta pv ON pv.id = d.pedido_id JOIN productos p ON p.id = d.producto_id WHERE d.id = @id
            """, ("@id", id)))!;
    }
}
