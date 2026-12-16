using System.Globalization;
using System.Text;
using System.Text.Json;
using ClosedXML.Excel;
using VulpexErp.Api.Data;
using VulpexErp.Api.Security;
using QuestPDF.Fluent;
using QuestPDF.Helpers;

namespace VulpexErp.Api.Services;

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
                   CASE WHEN COALESCE(SUM(s.cantidad), 0) > 0
                        THEN ROUND(SUM(s.cantidad * COALESCE(NULLIF(s.costo_promedio, 0), p.costo)) / SUM(s.cantidad), 4)
                        ELSE p.costo END AS costo,
                   p.precio,
                   COALESCE(ROUND(SUM(s.cantidad * COALESCE(NULLIF(s.costo_promedio, 0), p.costo)), 2), 0) AS valorCosto,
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
            sb.AppendLine("Codigo,Producto,Categoria,Stock,CostoPromedio,Precio,ValorCosto,ValorVenta");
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

    public async Task<byte[]> ExportarReporteAsync(string tipo, string formato)
    {
        formato = (formato ?? "csv").Trim().ToLowerInvariant();
        if (formato == "csv") return Encoding.UTF8.GetBytes(await ExportarCsvAsync(tipo));
        var tablas = await ObtenerTablasExportacionAsync(tipo);
        return formato switch
        {
            "excel" => GenerarExcel(tablas),
            "pdf" => GenerarPdf($"Reporte de {tipo}", tablas),
            _ => throw new ArgumentException("Formato de exportación desconocido."),
        };
    }

    public async Task<byte[]> PdfComprobanteAsync(long id)
    {
        var comprobante = await _db.QueryOneAsync("""
            SELECT co.id, co.tipo, co.serie, co.numero, co.fecha, co.pedido_id AS pedidoId, co.subtotal, co.igv, co.total, co.estado,
                   c.nombre AS cliente, c.documento AS clienteDocumento, c.direccion AS clienteDireccion
            FROM comprobantes co JOIN clientes c ON c.id = co.cliente_id WHERE co.id = @id
            """, ("@id", id)) ?? throw ErpException.NoEncontrado("Comprobante no encontrado.");
        var lineas = await _db.QueryAsync("""
            SELECT p.codigo, p.nombre AS producto, p.unidad, l.cantidad, l.precio_unitario AS precio, l.subtotal
            FROM pedidos_venta_lineas l JOIN productos p ON p.id = l.producto_id
            WHERE l.pedido_id = @pedido ORDER BY l.id
            """, ("@pedido", comprobante["pedidoId"] ?? 0));
        var parametros = await _db.QueryAsync("SELECT clave, valor FROM parametros WHERE clave IN ('empresa_nombre','ruc_emisor')");
        var mapa = parametros.ToDictionary(p => Convert.ToString(p["clave"])!, p => Convert.ToString(p["valor"]) ?? "");
        var numero = $"{comprobante["serie"]}-{Convert.ToInt64(comprobante["numero"], CultureInfo.InvariantCulture):00000000}";
        var total = Convert.ToDecimal(comprobante["total"], CultureInfo.InvariantCulture);
        var subtotal = Convert.ToDecimal(comprobante["subtotal"], CultureInfo.InvariantCulture);
        var igv = Convert.ToDecimal(comprobante["igv"], CultureInfo.InvariantCulture);

        var documento = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(28);
                page.DefaultTextStyle(x => x.FontSize(9));
                page.Header().Column(col =>
                {
                    col.Item().Text(mapa.GetValueOrDefault("empresa_nombre", "Vulpex Manufactura S.A.C.")).SemiBold().FontSize(13);
                    col.Item().Text($"RUC {mapa.GetValueOrDefault("ruc_emisor", "20123456789")} · Documento interno de demostración");
                });
                page.Content().PaddingVertical(10).Column(col =>
                {
                    col.Item().PaddingTop(8).Row(row =>
                    {
                        row.RelativeItem().Column(c =>
                        {
                            c.Item().Text($"{Convert.ToString(comprobante["tipo"])!.ToUpperInvariant()} {numero}").SemiBold().FontSize(12);
                            c.Item().Text($"Emitido: {Convert.ToString(comprobante["fecha"])}");
                            c.Item().Text($"Estado: {Convert.ToString(comprobante["estado"])}");
                        });
                        row.RelativeItem().AlignRight().Column(c =>
                        {
                            c.Item().Text(Convert.ToString(comprobante["cliente"])).SemiBold();
                            c.Item().Text($"Doc.: {Convert.ToString(comprobante["clienteDocumento"])}");
                            if (!string.IsNullOrWhiteSpace(Convert.ToString(comprobante["clienteDireccion"]))) c.Item().Text(Convert.ToString(comprobante["clienteDireccion"]));
                        });
                    });
                    col.Item().PaddingTop(12).Table(table =>
                    {
                        table.ColumnsDefinition(c => { c.RelativeColumn(2); c.RelativeColumn(4); c.ConstantColumn(35); c.RelativeColumn(2); c.RelativeColumn(2); });
                        table.Header(h =>
                        {
                            foreach (var titulo in new[] { "Código", "Producto", "Cant.", "Precio", "Subtotal" })
                                h.Cell().Element(CellPdf).Text(titulo).SemiBold();
                        });
                        foreach (var l in lineas)
                        {
                            table.Cell().Element(CellPdf).Text(Convert.ToString(l["codigo"]) ?? "");
                            table.Cell().Element(CellPdf).Text(Convert.ToString(l["producto"]) ?? "");
                            table.Cell().Element(CellPdf).Text($"{Convert.ToDecimal(l["cantidad"], CultureInfo.InvariantCulture):0.##} {Convert.ToString(l["unidad"])}");
                            table.Cell().Element(CellPdf).AlignRight().Text($"US$ {Convert.ToDecimal(l["precio"], CultureInfo.InvariantCulture):0.00}");
                            table.Cell().Element(CellPdf).AlignRight().Text($"US$ {Convert.ToDecimal(l["subtotal"], CultureInfo.InvariantCulture):0.00}");
                        }
                    });
                    col.Item().PaddingTop(10).AlignRight().Column(c =>
                    {
                        c.Item().Text($"Subtotal: US$ {subtotal:0.00}");
                        c.Item().Text($"IGV (18%): US$ {igv:0.00}");
                        c.Item().Text($"Total: US$ {total:0.00}").SemiBold().FontSize(12);
                    });
                });
                page.Footer().AlignCenter().Text("Vulpex ERP · documento de demostración con datos ficticios, sin validez tributaria.").FontSize(7);
            });
        });
        return documento.GeneratePdf();
    }

    private async Task<List<(string Titulo, string[] Columnas, List<string[]> Filas)>> ObtenerTablasExportacionAsync(string tipo)
    {
        var tablas = new List<(string, string[], List<string[]>)>();
        string F(object? v) => Convert.ToString(v, CultureInfo.InvariantCulture) ?? string.Empty;
        string M(object? v) => Convert.ToDecimal(v ?? 0, CultureInfo.InvariantCulture).ToString("0.00", CultureInfo.InvariantCulture);
        if (tipo == "inventario")
        {
            var filas = await _db.QueryAsync("""
                SELECT p.codigo, p.nombre AS producto, p.categoria, COALESCE(SUM(s.cantidad), 0) AS stockTotal,
                       CASE WHEN COALESCE(SUM(s.cantidad), 0) > 0
                            THEN ROUND(SUM(s.cantidad * COALESCE(NULLIF(s.costo_promedio, 0), p.costo)) / SUM(s.cantidad), 4)
                            ELSE p.costo END AS costo,
                       p.precio,
                       COALESCE(ROUND(SUM(s.cantidad * COALESCE(NULLIF(s.costo_promedio, 0), p.costo)), 2), 0) AS valorCosto,
                       ROUND(COALESCE(SUM(s.cantidad), 0) * p.precio, 2) AS valorVenta
                FROM productos p LEFT JOIN stock s ON s.producto_id = p.id
                GROUP BY p.id ORDER BY valorCosto DESC
                """);
            tablas.Add(("Inventario", ["Código", "Producto", "Categoría", "Stock", "Costo prom.", "Precio", "Valor costo", "Valor venta"],
                filas.Select(f => new[] { F(f["codigo"]), F(f["producto"]), F(f["categoria"]), F(f["stockTotal"]), M(f["costo"]), M(f["precio"]), M(f["valorCosto"]), M(f["valorVenta"]) }).ToList()));
        }
        else if (tipo == "ventas")
        {
            var filas = await _db.QueryAsync("""
                SELECT c.nombre AS cliente, COUNT(p.id) AS pedidos, COALESCE(ROUND(SUM(p.total), 2), 0) AS total
                FROM clientes c LEFT JOIN pedidos_venta p ON p.cliente_id = c.id AND p.estado <> 'anulado'
                GROUP BY c.id ORDER BY total DESC
                """);
            tablas.Add(("Ventas por cliente", ["Cliente", "Pedidos", "Total"],
                filas.Select(f => new[] { F(f["cliente"]), F(f["pedidos"]), M(f["total"]) }).ToList()));
        }
        else if (tipo == "comprobantes")
        {
            var filas = await _db.QueryAsync("""
                SELECT co.serie || '-' || printf('%08d', co.numero) AS numero, co.fecha, c.nombre AS cliente,
                       co.tipo, co.total, co.estado, COALESCE(ds.estado_sunat, 'pendiente') AS estadoSunat
                FROM comprobantes co JOIN clientes c ON c.id = co.cliente_id
                LEFT JOIN documentos_sunat ds ON ds.comprobante_id = co.id
                ORDER BY co.fecha DESC, co.id DESC
                """);
            tablas.Add(("Comprobantes", ["Número", "Fecha", "Cliente", "Tipo", "Total", "Estado", "SUNAT simulado"],
                filas.Select(f => new[] { F(f["numero"]), F(f["fecha"]), F(f["cliente"]), F(f["tipo"]), M(f["total"]), F(f["estado"]), F(f["estadoSunat"]) }).ToList()));
        }
        else
        {
            throw new ArgumentException("Tipo de reporte desconocido.");
        }
        return tablas;
    }

    private static byte[] GenerarExcel(List<(string Titulo, string[] Columnas, List<string[]> Filas)> tablas)
    {
        using var libro = new XLWorkbook();
        foreach (var tabla in tablas)
        {
            var hoja = libro.Worksheets.Add(tabla.Titulo);
            for (var c = 0; c < tabla.Columnas.Length; c++) hoja.Cell(1, c + 1).Value = tabla.Columnas[c];
            hoja.Row(1).Style.Font.Bold = true;
            for (var f = 0; f < tabla.Filas.Count; f++)
                for (var c = 0; c < tabla.Filas[f].Length; c++) hoja.Cell(f + 2, c + 1).Value = tabla.Filas[f][c];
            hoja.Columns().AdjustToContents();
            hoja.SheetView.FreezeRows(1);
        }
        using var memoria = new MemoryStream();
        libro.SaveAs(memoria);
        return memoria.ToArray();
    }

    private static byte[] GenerarPdf(string titulo, List<(string Titulo, string[] Columnas, List<string[]> Filas)> tablas)
    {
        var documento = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.Margin(24);
                page.DefaultTextStyle(x => x.FontSize(7.5f));
                page.Header().PaddingBottom(6).Text(titulo).SemiBold().FontSize(14);
                page.Content().Column(col =>
                {
                    foreach (var tabla in tablas)
                    {
                        col.Item().PaddingBottom(4).Text(tabla.Titulo).SemiBold().FontSize(10);
                        col.Item().Table(table =>
                        {
                            table.ColumnsDefinition(c => { foreach (var _ in tabla.Columnas) c.RelativeColumn(); });
                            table.Header(h =>
                            {
                                foreach (var columna in tabla.Columnas)
                                    h.Cell().Element(CellPdf).Text(columna).SemiBold();
                            });
                            foreach (var fila in tabla.Filas)
                                foreach (var valor in fila) table.Cell().Element(CellPdf).Text(valor);
                        });
                        col.Item().PaddingBottom(10);
                    }
                });
                page.Footer().AlignCenter().Text("Vulpex ERP · datos ficticios de demostración").FontSize(7);
            });
        });
        return documento.GeneratePdf();
    }

    private static QuestPDF.Infrastructure.IContainer CellPdf(QuestPDF.Infrastructure.IContainer contenedor) =>
        contenedor.BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).PaddingVertical(2).PaddingHorizontal(3);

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
            SELECT COALESCE(ROUND(SUM(s.cantidad * COALESCE(NULLIF(s.costo_promedio, 0), p.costo)), 2), 0) AS valorCosto,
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
