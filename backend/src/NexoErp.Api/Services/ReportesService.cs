using System.Globalization;
using System.Text;
using System.Text.Json;
using NexoErp.Api.Data;
using NexoErp.Api.Security;

namespace NexoErp.Api.Services;

public sealed class ReportesService
{
    private readonly ErpDatabase _db;
    private readonly AuditoriaService _auditoria;

    public ReportesService(ErpDatabase db, AuditoriaService auditoria)
    {
        _db = db;
        _auditoria = auditoria;
    }

    public async Task<Dictionary<string, object?>> DashboardAsync()
    {
        var mesActual = DateTime.UtcNow.ToString("yyyy-MM");
        var hoy = DateTime.UtcNow.ToString("yyyy-MM-dd");

        var kpis = (await _db.QueryOneAsync("""
            SELECT
              COALESCE(ROUND((SELECT SUM(total) FROM pedidos_venta WHERE estado IN ('confirmado','despachado') AND substr(fecha,1,7) = @mes), 2), 0) AS ventasMes,
              (SELECT COUNT(*) FROM pedidos_venta WHERE estado IN ('borrador','confirmado')) AS pedidosPendientes,
              (SELECT COUNT(*) FROM ordenes_compra WHERE estado = 'pendiente') AS comprasPendientes,
              (SELECT COUNT(*) FROM stock WHERE cantidad < (SELECT stock_minimo FROM productos p WHERE p.id = stock.producto_id)) AS productosStockBajo,
              (SELECT COUNT(*) FROM vehiculos WHERE estado = 'en_taller') AS equiposTaller,
              COALESCE(ROUND((SELECT SUM(cantidad_producida) FROM ordenes_produccion WHERE substr(COALESCE(fecha_fin, fecha_inicio),1,7) = @mes), 2), 0) AS unidadesProducidas,
              COALESCE((SELECT ROUND(100.0 * SUM(CASE WHEN estado = 'presente' THEN 1 ELSE 0 END) / NULLIF(COUNT(*), 0), 1)
                        FROM asistencias WHERE fecha = @hoy), 0) AS asistenciaHoy,
              COALESCE(ROUND((SELECT SUM(total) FROM comprobantes WHERE estado = 'emitido' AND substr(fecha,1,7) = @mes), 2), 0) AS facturadoMes
            """, ("@mes", mesActual), ("@hoy", hoy)))!;

        var seisMeses = Enumerable.Range(0, 6)
            .Select(i => new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(-(5 - i)).ToString("yyyy-MM"))
            .ToList();
        var ventasCrudas = await _db.QueryAsync("""
            SELECT substr(fecha, 1, 7) AS mes, COALESCE(ROUND(SUM(total), 2), 0) AS total
            FROM pedidos_venta WHERE estado <> 'anulado' AND substr(fecha, 1, 7) >= @desde
            GROUP BY substr(fecha, 1, 7)
            """, ("@desde", seisMeses[0]));
        var mapaVentas = ventasCrudas.ToDictionary(f => Convert.ToString(f["mes"])!, f => Convert.ToDecimal(f["total"], CultureInfo.InvariantCulture));
        var ventasPorMes = seisMeses.Select(m => new Dictionary<string, object?>
        {
            ["mes"] = m,
            ["total"] = mapaVentas.TryGetValue(m, out var total) ? total : 0m,
        }).ToList();

        var stockCritico = await _db.QueryAsync("""
            SELECT p.codigo, p.nombre AS producto, a.nombre AS almacen, s.cantidad, p.stock_minimo AS stockMinimo,
                   ROUND(p.stock_minimo - s.cantidad, 2) AS deficit
            FROM stock s JOIN productos p ON p.id = s.producto_id JOIN almacenes a ON a.id = s.almacen_id
            WHERE s.cantidad < p.stock_minimo
            ORDER BY deficit DESC LIMIT 8
            """);
        var movimientos = await _db.QueryAsync("""
            SELECT m.id, m.fecha, m.tipo, m.cantidad, p.nombre AS producto, a.nombre AS almacen, m.motivo
            FROM movimientos_stock m JOIN productos p ON p.id = m.producto_id JOIN almacenes a ON a.id = m.almacen_id
            ORDER BY m.id DESC LIMIT 8
            """);
        var alertas = await _db.QueryAsync("""
            SELECT 'documento' AS tipo, 'Documento por vencer' AS titulo, 'El vehículo ' || placa || ' tiene documento que vence el ' || documento_vence AS detalle
            FROM vehiculos WHERE documento_vence IS NOT NULL AND date(documento_vence) <= date('now', '+30 days')
            UNION ALL
            SELECT 'mantenimiento', 'Mantenimiento próximo', 'El vehículo ' || placa || ' tiene mantenimiento programado para ' || proximo_mantenimiento
            FROM vehiculos WHERE proximo_mantenimiento IS NOT NULL AND date(proximo_mantenimiento) <= date('now', '+7 days') AND estado = 'operativo'
            UNION ALL
            SELECT 'tarea', 'Tarea prioritaria', titulo FROM tareas WHERE prioridad = 'alta' AND estado <> 'completada'
            ORDER BY tipo LIMIT 8
            """);

        return new Dictionary<string, object?>
        {
            ["kpis"] = kpis,
            ["ventasPorMes"] = ventasPorMes,
            ["stockCritico"] = stockCritico,
            ["ultimosMovimientos"] = movimientos,
            ["alertas"] = alertas,
        };
    }

    public async Task<Dictionary<string, object?>> ReportesAsync()
    {
        var mes = DateTime.UtcNow.ToString("yyyy-MM");
        var valorizacion = await _db.QueryAsync("""
            SELECT p.codigo, p.nombre AS producto, p.categoria, COALESCE(SUM(s.cantidad), 0) AS stockTotal,
                   p.costo, p.precio, ROUND(COALESCE(SUM(s.cantidad), 0) * p.costo, 2) AS valorCosto,
                   ROUND(COALESCE(SUM(s.cantidad), 0) * p.precio, 2) AS valorVenta
            FROM productos p LEFT JOIN stock s ON s.producto_id = p.id
            GROUP BY p.id ORDER BY valorCosto DESC
            """);
        var ventasPorCliente = await _db.QueryAsync("""
            SELECT c.nombre AS cliente, COUNT(p.id) AS pedidos, COALESCE(ROUND(SUM(p.total), 2), 0) AS total
            FROM clientes c LEFT JOIN pedidos_venta p ON p.cliente_id = c.id AND p.estado <> 'anulado'
            GROUP BY c.id ORDER BY total DESC
            """);
        var asistencia = await _db.QueryAsync("""
            SELECT e.nombre AS empleado, e.area, COUNT(a.id) AS diasRegistrados,
                   SUM(CASE WHEN a.estado = 'presente' THEN 1 ELSE 0 END) AS presentes,
                   SUM(CASE WHEN a.estado = 'falta' THEN 1 ELSE 0 END) AS faltas,
                   COALESCE(SUM(a.horas), 0) AS horas
            FROM empleados e LEFT JOIN asistencias a ON a.empleado_id = e.id AND substr(a.fecha, 1, 7) = @mes
            WHERE e.activo = 1 GROUP BY e.id ORDER BY e.nombre
            """, ("@mes", mes));
        var produccion = await _db.QueryAsync("""
            SELECT p.nombre AS producto, COUNT(o.id) AS ordenes, COALESCE(ROUND(SUM(o.cantidad_producida), 2), 0) AS unidades,
                   COALESCE(ROUND(SUM(o.merma), 2), 0) AS merma
            FROM ordenes_produccion o JOIN productos p ON p.id = o.producto_id
            WHERE substr(COALESCE(o.fecha_fin, o.fecha_inicio), 1, 7) = @mes
            GROUP BY p.id ORDER BY unidades DESC
            """, ("@mes", mes));

        return new Dictionary<string, object?>
        {
            ["valorizacion"] = valorizacion,
            ["ventasPorCliente"] = ventasPorCliente,
            ["asistencia"] = asistencia,
            ["produccion"] = produccion,
        };
    }

    public async Task<string> ExportarCsvAsync(string tipo)
    {
        var sb = new StringBuilder();
        if (tipo == "inventario")
        {
            var reportes = await ReportesAsync();
            var filas = (List<Dictionary<string, object?>>)reportes["valorizacion"]!;
            sb.AppendLine("Codigo,Producto,Categoria,Stock,Costo,Precio,ValorCosto,ValorVenta");
            foreach (var f in filas)
            {
                sb.AppendLine(string.Join(',', new[]
                {
                    Csv(f["codigo"]), Csv(f["producto"]), Csv(f["categoria"]), Csv(f["stockTotal"]),
                    Csv(f["costo"]), Csv(f["precio"]), Csv(f["valorCosto"]), Csv(f["valorVenta"]),
                }));
            }
        }
        else if (tipo == "ventas")
        {
            var filas = await _db.QueryAsync("""
                SELECT c.nombre AS cliente, COUNT(p.id) AS pedidos, COALESCE(ROUND(SUM(p.total), 2), 0) AS total
                FROM clientes c LEFT JOIN pedidos_venta p ON p.cliente_id = c.id AND p.estado <> 'anulado'
                GROUP BY c.id ORDER BY total DESC
                """);
            sb.AppendLine("Cliente,Pedidos,Total");
            foreach (var f in filas) sb.AppendLine(string.Join(',', Csv(f["cliente"]), Csv(f["pedidos"]), Csv(f["total"])));
        }
        else if (tipo == "comprobantes")
        {
            var filas = await _db.QueryAsync("""
                SELECT co.serie || '-' || printf('%08d', co.numero) AS numero, co.fecha, c.nombre AS cliente,
                       co.tipo, co.total, co.estado
                FROM comprobantes co JOIN clientes c ON c.id = co.cliente_id ORDER BY co.id DESC
                """);
            sb.AppendLine("Numero,Fecha,Cliente,Tipo,Total,Estado");
            foreach (var f in filas)
            {
                sb.AppendLine(string.Join(',', Csv(f["numero"]), Csv(f["fecha"]), Csv(f["cliente"]), Csv(f["tipo"]), Csv(f["total"]), Csv(f["estado"])));
            }
        }
        else
        {
            throw new ArgumentException("Tipo de reporte desconocido.");
        }
        return sb.ToString();
    }

    public async Task<List<Dictionary<string, object?>>> ListarCierresAsync()
    {
        var filas = await _db.QueryAsync("""
            SELECT periodo, cerrado_en AS cerradoEn, usuario, resumen_json AS resumenJson
            FROM cierres_mensuales ORDER BY periodo DESC LIMIT 24
            """);
        foreach (var fila in filas)
        {
            var json = Convert.ToString(fila["resumenJson"]);
            fila["resumen"] = json is null ? null : JsonSerializer.Deserialize<JsonElement>(json);
            fila.Remove("resumenJson");
        }
        return filas;
    }

    public async Task<Dictionary<string, object?>> CerrarMesAsync(string periodo, long usuarioId, string usuario)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(periodo, @"^\d{4}-\d{2}$"))
            throw ErpException.Invalido("periodo-invalido", "El periodo debe tener formato YYYY-MM.");
        await using var conexion = _db.Abrir();
        using var tx = _db.IniciarTransaccion(conexion);
        var existente = await _db.QueryOneAsync(conexion, tx, "SELECT periodo FROM cierres_mensuales WHERE periodo = @p", ("@p", periodo));
        if (existente is not null) throw ErpException.Conflicto("periodo-cerrado", "El periodo ya tiene un cierre registrado.");

        var ventas = await _db.QueryOneAsync(conexion, tx, """
            SELECT COALESCE(ROUND(SUM(total), 2), 0) AS total, COUNT(*) AS pedidos
            FROM pedidos_venta WHERE estado <> 'anulado' AND substr(fecha, 1, 7) = @p
            """, ("@p", periodo));
        var compras = await _db.QueryOneAsync(conexion, tx, """
            SELECT COALESCE(ROUND(SUM(total), 2), 0) AS total, COUNT(*) AS ordenes
            FROM ordenes_compra WHERE estado = 'recibida' AND substr(fecha, 1, 7) = @p
            """, ("@p", periodo));
        var inventario = await _db.QueryOneAsync(conexion, tx, """
            SELECT COALESCE(ROUND(SUM(s.cantidad * p.costo), 2), 0) AS valorCosto,
                   COALESCE(ROUND(SUM(s.cantidad * p.precio), 2), 0) AS valorVenta
            FROM stock s JOIN productos p ON p.id = s.producto_id
            """);
        var produccion = await _db.QueryOneAsync(conexion, tx, """
            SELECT COALESCE(ROUND(SUM(cantidad_producida), 2), 0) AS unidades, COALESCE(ROUND(SUM(merma), 2), 0) AS merma
            FROM ordenes_produccion WHERE substr(COALESCE(fecha_fin, fecha_inicio), 1, 7) = @p
            """, ("@p", periodo));
        var resumen = JsonSerializer.Serialize(new
        {
            ventas,
            compras,
            inventario,
            produccion,
        });
        await _db.ExecAsync(conexion, tx, """
            INSERT INTO cierres_mensuales (periodo, cerrado_en, usuario_id, usuario, resumen_json)
            VALUES (@p, @f, @u, @us, @r)
            """, ("@p", periodo), ("@f", DateTime.UtcNow.ToString("s")), ("@u", usuarioId), ("@us", usuario), ("@r", resumen));
        await _auditoria.RegistrarEnTransaccionAsync(conexion, tx, usuarioId, usuario, "CIERRE", "cierres_mensuales", periodo, $"Cierre mensual {periodo}");
        tx.Commit();
        return new Dictionary<string, object?>
        {
            ["periodo"] = periodo,
            ["cerradoEn"] = DateTime.UtcNow.ToString("s"),
            ["usuario"] = usuario,
            ["resumen"] = JsonSerializer.Deserialize<JsonElement>(resumen),
        };
    }

    private static string Csv(object? valor)
    {
        var texto = Convert.ToString(valor, CultureInfo.InvariantCulture) ?? string.Empty;
        return texto.Contains(',') || texto.Contains('"') || texto.Contains('\n')
            ? $"\"{texto.Replace("\"", "\"\"")}\""
            : texto;
    }
}
