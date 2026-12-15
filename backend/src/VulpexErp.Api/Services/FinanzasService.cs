using System.Globalization;
using VulpexErp.Api.Data;
using VulpexErp.Api.Models;
using VulpexErp.Api.Security;

namespace VulpexErp.Api.Services;

public sealed class FinanzasService
{
    private readonly ErpDatabase _db;
    private readonly AuditoriaService _auditoria;

    public FinanzasService(ErpDatabase db, AuditoriaService auditoria)
    {
        _db = db;
        _auditoria = auditoria;
    }

    public async Task<List<Dictionary<string, object?>>> CuentasPorCobrarAsync()
    {
        return await _db.QueryAsync("""
            SELECT co.id AS comprobanteId, co.serie || '-' || printf('%08d', co.numero) AS numeroCompleto,
                   co.tipo, co.fecha, c.nombre AS cliente,
                   ROUND(co.total, 2) AS total,
                   COALESCE((SELECT ROUND(SUM(n.monto), 2) FROM notas_comprobante n WHERE n.comprobante_id = co.id AND n.tipo = 'credito'), 0) AS notasCredito,
                   COALESCE((SELECT ROUND(SUM(n.monto), 2) FROM notas_comprobante n WHERE n.comprobante_id = co.id AND n.tipo = 'debito'), 0) AS notasDebito,
                   COALESCE((SELECT ROUND(SUM(pg.monto), 2) FROM pagos pg WHERE pg.comprobante_id = co.id AND pg.tipo = 'cobro'), 0) AS pagado,
                   ROUND(co.total
                     - COALESCE((SELECT SUM(n.monto) FROM notas_comprobante n WHERE n.comprobante_id = co.id AND n.tipo = 'credito'), 0)
                     + COALESCE((SELECT SUM(n.monto) FROM notas_comprobante n WHERE n.comprobante_id = co.id AND n.tipo = 'debito'), 0)
                     - COALESCE((SELECT SUM(pg.monto) FROM pagos pg WHERE pg.comprobante_id = co.id AND pg.tipo = 'cobro'), 0), 2) AS saldo
            FROM comprobantes co JOIN clientes c ON c.id = co.cliente_id
            WHERE co.estado = 'emitido'
            ORDER BY co.fecha DESC, co.id DESC
            """);
    }

    public async Task<List<Dictionary<string, object?>>> CuentasPorPagarAsync()
    {
        return await _db.QueryAsync("""
            SELECT o.id AS ordenId, o.numero, o.fecha, pr.nombre AS proveedor,
                   ROUND(o.total, 2) AS total,
                   COALESCE((SELECT ROUND(SUM(pg.monto), 2) FROM pagos pg WHERE pg.orden_compra_id = o.id AND pg.tipo = 'pago'), 0) AS pagado,
                   ROUND(o.total - COALESCE((SELECT SUM(pg.monto) FROM pagos pg WHERE pg.orden_compra_id = o.id AND pg.tipo = 'pago'), 0), 2) AS saldo
            FROM ordenes_compra o JOIN proveedores pr ON pr.id = o.proveedor_id
            WHERE o.estado = 'recibida'
            ORDER BY o.fecha DESC, o.id DESC
            """);
    }

    public async Task<Dictionary<string, object?>> ResumenAsync()
    {
        var cxc = await CuentasPorCobrarAsync();
        var cxp = await CuentasPorPagarAsync();
        var movimientos = await _db.QueryOneAsync("""
            SELECT COALESCE(ROUND(SUM(CASE WHEN tipo = 'cobro' THEN monto ELSE 0 END), 2), 0) AS cobrado,
                   COALESCE(ROUND(SUM(CASE WHEN tipo = 'pago' THEN monto ELSE 0 END), 2), 0) AS pagado
            FROM pagos
            """);
        var cobrado = Convert.ToDecimal(movimientos?["cobrado"] ?? 0, CultureInfo.InvariantCulture);
        var pagado = Convert.ToDecimal(movimientos?["pagado"] ?? 0, CultureInfo.InvariantCulture);
        return new Dictionary<string, object?>
        {
            ["totalPorCobrar"] = cxc.Sum(f => Convert.ToDecimal(f["saldo"] ?? 0, CultureInfo.InvariantCulture)),
            ["totalPorPagar"] = cxp.Sum(f => Convert.ToDecimal(f["saldo"] ?? 0, CultureInfo.InvariantCulture)),
            ["cobrado"] = cobrado,
            ["pagado"] = pagado,
            ["flujoNeto"] = cobrado - pagado,
        };
    }

    public async Task<Dictionary<string, object?>> RegistrarPagoAsync(PagoRequest p, long usuarioId, string usuario)
    {
        var tipo = p.Tipo?.Trim().ToLowerInvariant();
        if (tipo is not ("cobro" or "pago")) throw ErpException.Invalido("tipo-invalido", "El tipo debe ser cobro o pago.");
        var monto = Math.Round(p.Monto ?? 0, 2, MidpointRounding.AwayFromZero);
        if (monto <= 0) throw ErpException.Invalido("monto-invalido", "El monto debe ser mayor a cero.");

        await using var conexion = _db.Abrir();
        using var tx = _db.IniciarTransaccion(conexion);
        decimal saldo;
        if (tipo == "cobro")
        {
            if (p.ComprobanteId is null) throw ErpException.Invalido("comprobante-requerido", "El cobro requiere comprobanteId.");
            var fila = await _db.QueryOneAsync(conexion, tx, """
                SELECT co.id, co.total, co.estado,
                       COALESCE((SELECT SUM(n.monto) FROM notas_comprobante n WHERE n.comprobante_id = co.id AND n.tipo = 'credito'), 0) AS credito,
                       COALESCE((SELECT SUM(n.monto) FROM notas_comprobante n WHERE n.comprobante_id = co.id AND n.tipo = 'debito'), 0) AS debito,
                       COALESCE((SELECT SUM(pg.monto) FROM pagos pg WHERE pg.comprobante_id = co.id AND pg.tipo = 'cobro'), 0) AS pagado
                FROM comprobantes co WHERE co.id = @id
                """, ("@id", p.ComprobanteId)) ?? throw ErpException.NoEncontrado("Comprobante no encontrado.");
            if (Convert.ToString(fila["estado"]) != "emitido") throw ErpException.Conflicto("comprobante-anulado", "No se puede cobrar un comprobante anulado.");
            saldo = Convert.ToDecimal(fila["total"], CultureInfo.InvariantCulture) - Convert.ToDecimal(fila["credito"], CultureInfo.InvariantCulture)
                + Convert.ToDecimal(fila["debito"], CultureInfo.InvariantCulture) - Convert.ToDecimal(fila["pagado"], CultureInfo.InvariantCulture);
        }
        else
        {
            if (p.OrdenCompraId is null) throw ErpException.Invalido("orden-requerida", "El pago requiere ordenCompraId.");
            var fila = await _db.QueryOneAsync(conexion, tx, """
                SELECT o.id, o.total, o.estado,
                       COALESCE((SELECT SUM(pg.monto) FROM pagos pg WHERE pg.orden_compra_id = o.id AND pg.tipo = 'pago'), 0) AS pagado
                FROM ordenes_compra o WHERE o.id = @id
                """, ("@id", p.OrdenCompraId)) ?? throw ErpException.NoEncontrado("Orden de compra no encontrada.");
            if (Convert.ToString(fila["estado"]) != "recibida") throw ErpException.Conflicto("orden-no-recibida", "Solo se puede pagar una orden recibida.");
            saldo = Convert.ToDecimal(fila["total"], CultureInfo.InvariantCulture) - Convert.ToDecimal(fila["pagado"], CultureInfo.InvariantCulture);
        }
        if (monto > saldo) throw ErpException.Conflicto("monto-excede-saldo", $"El monto excede el saldo pendiente ({saldo:0.00}).");

        var fecha = DateTime.UtcNow.ToString("yyyy-MM-dd");
        var id = await _db.ScalarLongAsync(conexion, tx, """
            INSERT INTO pagos (tipo, comprobante_id, orden_compra_id, fecha, monto, medio, referencia, nota, usuario_id)
            VALUES (@t, @c, @o, @f, @m, @me, @ref, @n, @u) RETURNING id
            """, ("@t", tipo), ("@c", p.ComprobanteId), ("@o", p.OrdenCompraId), ("@f", fecha), ("@m", monto),
            ("@me", p.Medio ?? "Transferencia"), ("@ref", p.Referencia), ("@n", p.Nota), ("@u", usuarioId));
        await _auditoria.RegistrarEnTransaccionAsync(conexion, tx, usuarioId, usuario, "PAGO", "pagos", id.ToString(), $"{tipo} {monto:0.00}");
        tx.Commit();
        return (await _db.QueryOneAsync("""
            SELECT id, tipo, comprobante_id AS comprobanteId, orden_compra_id AS ordenCompraId, fecha, monto, medio, referencia, nota
            FROM pagos WHERE id = @id
            """, ("@id", id)))!;
    }

    public async Task<Dictionary<string, object?>> RegistrarNotaAsync(long comprobanteId, NotaComprobanteRequest p, long usuarioId, string usuario)
    {
        var tipo = p.Tipo?.Trim().ToLowerInvariant();
        if (tipo is not ("credito" or "debito")) throw ErpException.Invalido("tipo-invalido", "El tipo de nota debe ser credito o debito.");
        var monto = Math.Round(p.Monto ?? 0, 2, MidpointRounding.AwayFromZero);
        if (monto <= 0) throw ErpException.Invalido("monto-invalido", "El monto debe ser mayor a cero.");
        if (string.IsNullOrWhiteSpace(p.Motivo)) throw ErpException.Invalido("motivo-requerido", "El motivo es obligatorio.");

        await using var conexion = _db.Abrir();
        using var tx = _db.IniciarTransaccion(conexion);
        var fila = await _db.QueryOneAsync(conexion, tx, """
            SELECT co.id, co.total, co.estado,
                   COALESCE((SELECT SUM(n.monto) FROM notas_comprobante n WHERE n.comprobante_id = co.id AND n.tipo = 'credito'), 0) AS credito,
                   COALESCE((SELECT SUM(n.monto) FROM notas_comprobante n WHERE n.comprobante_id = co.id AND n.tipo = 'debito'), 0) AS debito,
                   COALESCE((SELECT SUM(pg.monto) FROM pagos pg WHERE pg.comprobante_id = co.id AND pg.tipo = 'cobro'), 0) AS pagado
            FROM comprobantes co WHERE co.id = @id
            """, ("@id", comprobanteId)) ?? throw ErpException.NoEncontrado("Comprobante no encontrado.");
        if (Convert.ToString(fila["estado"]) != "emitido") throw ErpException.Conflicto("comprobante-anulado", "No se pueden agregar notas a un comprobante anulado.");
        if (tipo == "credito")
        {
            var saldo = Convert.ToDecimal(fila["total"], CultureInfo.InvariantCulture) - Convert.ToDecimal(fila["credito"], CultureInfo.InvariantCulture)
                + Convert.ToDecimal(fila["debito"], CultureInfo.InvariantCulture) - Convert.ToDecimal(fila["pagado"], CultureInfo.InvariantCulture);
            if (monto > saldo) throw ErpException.Conflicto("monto-excede-saldo", $"La nota de crédito excede el saldo pendiente ({saldo:0.00}).");
        }
        var fecha = DateTime.UtcNow.ToString("yyyy-MM-dd");
        var id = await _db.ScalarLongAsync(conexion, tx, """
            INSERT INTO notas_comprobante (comprobante_id, tipo, motivo, monto, fecha, usuario_id)
            VALUES (@c, @t, @m, @mo, @f, @u) RETURNING id
            """, ("@c", comprobanteId), ("@t", tipo), ("@m", p.Motivo.Trim()), ("@mo", monto), ("@f", fecha), ("@u", usuarioId));
        await _auditoria.RegistrarEnTransaccionAsync(conexion, tx, usuarioId, usuario, "NOTA", "comprobantes", comprobanteId.ToString(), $"{tipo} {monto:0.00}");
        tx.Commit();
        return (await _db.QueryOneAsync("SELECT id, comprobante_id AS comprobanteId, tipo, motivo, monto, fecha FROM notas_comprobante WHERE id = @id", ("@id", id)))!;
    }

    public async Task<List<Dictionary<string, object?>>> ListarPagosAsync() =>
        await _db.QueryAsync("""
            SELECT p.id, p.tipo, p.fecha, p.monto, p.medio, p.referencia, p.nota,
                   p.comprobante_id AS comprobanteId, p.orden_compra_id AS ordenCompraId,
                   COALESCE(c.serie || '-' || printf('%08d', c.numero), o.numero) AS documento,
                   u.usuario
            FROM pagos p
            LEFT JOIN comprobantes c ON c.id = p.comprobante_id
            LEFT JOIN ordenes_compra o ON o.id = p.orden_compra_id
            LEFT JOIN usuarios u ON u.id = p.usuario_id
            ORDER BY p.id DESC LIMIT 200
            """);
}
