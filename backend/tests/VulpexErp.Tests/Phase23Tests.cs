using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace VulpexErp.Tests;

public sealed class Phase23Tests : IDisposable
{
    private readonly string _carpeta;
    private readonly WebApplicationFactory<Program> _fabrica;
    private readonly HttpClient _anonimo;

    public Phase23Tests()
    {
        _carpeta = Path.Combine(Path.GetTempPath(), "vulpex-erp-phase23-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_carpeta);
        var rutaDb = Path.Combine(_carpeta, "erp.db");
        _fabrica = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?> { ["Erp:RutaBaseDatos"] = rutaDb });
            });
        });
        _anonimo = _fabrica.CreateClient();
    }

    private async Task<HttpClient> ComoAsync(string usuario, string password)
    {
        var respuesta = await _anonimo.PostAsJsonAsync("/api/auth/login", new { usuario, password });
        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var token = (await respuesta.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
        var cliente = _fabrica.CreateClient();
        cliente.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return cliente;
    }

    private static async Task<JsonElement> LeerAsync(HttpResponseMessage respuesta)
    {
        var texto = await respuesta.Content.ReadAsStringAsync();
        Assert.False(string.IsNullOrWhiteSpace(texto), $"Respuesta vacía con estado {respuesta.StatusCode}");
        return JsonDocument.Parse(texto).RootElement.Clone();
    }

    [Fact]
    public async Task FinanzasCxcCxpPagosParcialesYNotas()
    {
        var gerencia = await ComoAsync("gerencia", "gerencia123");
        var resumen = await LeerAsync(await gerencia.GetAsync("/api/finanzas/resumen"));
        Assert.True(resumen.GetProperty("totalPorCobrar").GetDecimal() > 0);
        Assert.True(resumen.GetProperty("totalPorPagar").GetDecimal() > 0);

        var ventas = await ComoAsync("ventas", "ventas123");
        var cobro = await ventas.PostAsJsonAsync("/api/finanzas/pagos", new { tipo = "cobro", comprobanteId = 1, monto = 500m, medio = "Transferencia" });
        Assert.Equal(HttpStatusCode.OK, cobro.StatusCode);
        var cxc = await LeerAsync(await ventas.GetAsync("/api/finanzas/cuentas-por-cobrar"));
        var fila = cxc.EnumerateArray().First(c => c.GetProperty("comprobanteId").GetInt64() == 1);
        Assert.Equal(1286.2m - 500m, fila.GetProperty("saldo").GetDecimal());

        var sobrepago = await ventas.PostAsJsonAsync("/api/finanzas/pagos", new { tipo = "cobro", comprobanteId = 1, monto = 99999m });
        Assert.Equal(HttpStatusCode.Conflict, sobrepago.StatusCode);

        var nota = await ventas.PostAsJsonAsync("/api/comprobantes/1/notas", new { tipo = "credito", motivo = "Descuento comercial", monto = 100m });
        Assert.Equal(HttpStatusCode.OK, nota.StatusCode);
        var notaExcedida = await ventas.PostAsJsonAsync("/api/comprobantes/1/notas", new { tipo = "credito", motivo = "Excede", monto = 99999m });
        Assert.Equal(HttpStatusCode.Conflict, notaExcedida.StatusCode);

        var cxc2 = await LeerAsync(await ventas.GetAsync("/api/finanzas/cuentas-por-cobrar"));
        var saldo2 = cxc2.EnumerateArray().First(c => c.GetProperty("comprobanteId").GetInt64() == 1).GetProperty("saldo").GetDecimal();
        Assert.Equal(1286.2m - 500m - 100m, saldo2);

        var logistica = await ComoAsync("logistica", "logistica123");
        var pago = await logistica.PostAsJsonAsync("/api/finanzas/pagos", new { tipo = "pago", ordenCompraId = 1, monto = 1000m });
        Assert.Equal(HttpStatusCode.OK, pago.StatusCode);
        var cxp = await LeerAsync(await logistica.GetAsync("/api/finanzas/cuentas-por-pagar"));
        var filaCxp = cxp.EnumerateArray().First(o => o.GetProperty("ordenId").GetInt64() == 1);
        Assert.Equal(2265.6m - 1000m, filaCxp.GetProperty("saldo").GetDecimal());

        var rrhh = await ComoAsync("rrhh", "rrhh123");
        Assert.Equal(HttpStatusCode.Forbidden, (await rrhh.PostAsJsonAsync("/api/finanzas/pagos", new { tipo = "cobro", comprobanteId = 1, monto = 1m })).StatusCode);
    }

    [Fact]
    public async Task RequerimientosConAprobacionYSegregacionDeFunciones()
    {
        var logistica = await ComoAsync("logistica", "logistica123");
        var creado = await logistica.PostAsJsonAsync("/api/requerimientos", new { descripcion = "Repuestos para planta", area = "Planta", montoEstimado = 4500m });
        Assert.Equal(HttpStatusCode.OK, creado.StatusCode);
        var req = await LeerAsync(creado);
        var id = req.GetProperty("id").GetInt64();
        Assert.StartsWith("REQ-", req.GetProperty("numero").GetString());
        Assert.Equal("pendiente", req.GetProperty("estado").GetString());

        var intentoLogistica = await logistica.PostAsJsonAsync($"/api/requerimientos/{id}/decidir", new { decision = "aprobar" });
        Assert.Equal(HttpStatusCode.Forbidden, intentoLogistica.StatusCode);

        var gerencia = await ComoAsync("gerencia", "gerencia123");
        var aprobado = await gerencia.PostAsJsonAsync($"/api/requerimientos/{id}/decidir", new { decision = "aprobar" });
        Assert.Equal(HttpStatusCode.OK, aprobado.StatusCode);
        Assert.Equal("aprobado", (await LeerAsync(aprobado)).GetProperty("estado").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await gerencia.PostAsJsonAsync($"/api/requerimientos/{id}/decidir", new { decision = "rechazar" })).StatusCode);

        var admin = await ComoAsync("admin", "admin123");
        var propio = await LeerAsync(await admin.PostAsJsonAsync("/api/requerimientos", new { descripcion = "Solicitud admin", area = "TI", montoEstimado = 100m }));
        var segregacion = await admin.PostAsJsonAsync($"/api/requerimientos/{propio.GetProperty("id").GetInt64()}/decidir", new { decision = "aprobar" });
        Assert.Equal(HttpStatusCode.Forbidden, segregacion.StatusCode);
        Assert.Equal("segregacion", (await LeerAsync(segregacion)).GetProperty("error").GetString());
    }

    [Fact]
    public async Task DevolucionReponeStockYGeneraNotaCredito()
    {
        var ventas = await ComoAsync("ventas", "ventas123");
        var pedido = await LeerAsync(await ventas.PostAsJsonAsync("/api/pedidos-venta", new
        {
            clienteId = 1,
            lineas = new[] { new { productoId = 1, cantidad = 2m, precioUnitario = 12.5m } },
        }));
        var id = pedido.GetProperty("id").GetInt64();
        await ventas.PostAsync($"/api/pedidos-venta/{id}/confirmar", null);
        await ventas.PostAsJsonAsync($"/api/pedidos-venta/{id}/despachar", new { almacenId = 1 });
        var comprobante = await LeerAsync(await ventas.PostAsJsonAsync($"/api/comprobantes/desde-pedido/{id}", new { tipo = "factura" }));
        var comprobanteId = comprobante.GetProperty("id").GetInt64();
        var stockAntes = (await LeerAsync(await ventas.GetAsync("/api/stock?almacenId=1&q=MAT-001"))).EnumerateArray().First().GetProperty("cantidad").GetDecimal();

        var dev = await ventas.PostAsJsonAsync($"/api/pedidos-venta/{id}/devolver", new { productoId = 1, cantidad = 1m, motivo = "Producto observado" });
        Assert.Equal(HttpStatusCode.OK, dev.StatusCode);
        Assert.Equal(12.5m, (await LeerAsync(dev)).GetProperty("monto").GetDecimal());
        var stockDespues = (await LeerAsync(await ventas.GetAsync("/api/stock?almacenId=1&q=MAT-001"))).EnumerateArray().First().GetProperty("cantidad").GetDecimal();
        Assert.Equal(stockAntes + 1m, stockDespues);

        var cxc = await LeerAsync(await ventas.GetAsync("/api/finanzas/cuentas-por-cobrar"));
        var fila = cxc.EnumerateArray().First(c => c.GetProperty("comprobanteId").GetInt64() == comprobanteId);
        Assert.Equal(12.5m, fila.GetProperty("notasCredito").GetDecimal());

        var excedida = await ventas.PostAsJsonAsync($"/api/pedidos-venta/{id}/devolver", new { productoId = 1, cantidad = 5m, motivo = "Demasiado" });
        Assert.Equal(HttpStatusCode.Conflict, excedida.StatusCode);
    }

    [Fact]
    public async Task LotesVencimientosYCierreMensual()
    {
        var almacen = await ComoAsync("almacen", "almacen123");
        var porVencer = await LeerAsync(await almacen.GetAsync("/api/stock/lotes?porVencer=true"));
        Assert.True(porVencer.GetArrayLength() >= 1);
        Assert.All(porVencer.EnumerateArray(), l => Assert.Equal(1, l.GetProperty("porVencer").GetInt32()));

        var lote = await almacen.PostAsJsonAsync("/api/stock/lotes", new
        {
            productoId = 2, almacenId = 1, codigo = "L-TEST-01", cantidad = 5m, costoUnitario = 52m, fechaVencimiento = DateTime.UtcNow.AddDays(10).ToString("yyyy-MM-dd"),
        });
        Assert.Equal(HttpStatusCode.OK, lote.StatusCode);

        var gerencia = await ComoAsync("gerencia", "gerencia123");
        var cierre = await gerencia.PostAsync("/api/cierres/2025-01", null);
        Assert.Equal(HttpStatusCode.OK, cierre.StatusCode);
        Assert.Equal("2025-01", (await LeerAsync(cierre)).GetProperty("periodo").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await gerencia.PostAsync("/api/cierres/2025-01", null)).StatusCode);
        var cierres = await LeerAsync(await gerencia.GetAsync("/api/cierres"));
        Assert.Contains(cierres.EnumerateArray(), c => c.GetProperty("periodo").GetString() == "2025-01");

        var ventas = await ComoAsync("ventas", "ventas123");
        Assert.Equal(HttpStatusCode.Forbidden, (await ventas.PostAsync("/api/cierres/2025-02", null)).StatusCode);
    }

    [Fact]
    public async Task FlotaEventosYGestionRrhhPlanilla()
    {
        var operaciones = await ComoAsync("operaciones", "operaciones123");
        var evento = await operaciones.PostAsJsonAsync("/api/flota/eventos", new
        {
            vehiculoId = 2, tipo = "combustible", detalle = "Tanque lleno", galones = 20m, importe = 300m, horometro = 11000m, conforme = true,
        });
        Assert.Equal(HttpStatusCode.OK, evento.StatusCode);
        var vehiculos = await LeerAsync(await operaciones.GetAsync("/api/vehiculos"));
        var cargador = vehiculos.EnumerateArray().First(v => v.GetProperty("id").GetInt64() == 2);
        Assert.Equal(11000m, cargador.GetProperty("horometro").GetDecimal());

        var rrhh = await ComoAsync("rrhh", "rrhh123");
        var hoy = DateTime.UtcNow.ToString("yyyy-MM-dd");
        Assert.Equal(HttpStatusCode.OK, (await rrhh.PostAsJsonAsync("/api/rrhh/novedades", new { empleadoId = 1, tipo = "hora_extra", fecha = hoy, horas = 4m, monto = 150m, detalle = "Turno adicional" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await rrhh.PostAsJsonAsync("/api/rrhh/novedades", new { empleadoId = 1, tipo = "adelanto", fecha = hoy, monto = 50m, detalle = "Adelanto" })).StatusCode);

        var planilla = await LeerAsync(await rrhh.GetAsync($"/api/rrhh/planilla?periodo={hoy[..7]}"));
        var empleado = planilla.GetProperty("empleados").EnumerateArray().First(e => e.GetProperty("empleadoId").GetInt64() == 1);
        Assert.Equal(150m, empleado.GetProperty("extras").GetDecimal());
        Assert.Equal(50m, empleado.GetProperty("adelantos").GetDecimal());
        Assert.Equal(2800m + 150m - 50m, empleado.GetProperty("neto").GetDecimal());

        Assert.Equal(HttpStatusCode.Forbidden, (await operaciones.GetAsync("/api/rrhh/planilla")).StatusCode);
    }

    [Fact]
    public async Task SunatSimuladaGeneraXmlFirmadoCdrYAceptaOBaja()
    {
        var ventas = await ComoAsync("ventas", "ventas123");
        var estado = await LeerAsync(await ventas.GetAsync("/api/sunat/estado"));
        Assert.Equal("beta-simulado", estado.GetProperty("ambiente").GetString());
        Assert.Contains("RSA-SHA256", estado.GetProperty("algoritmoFirma").GetString());

        var emision = await ventas.PostAsync("/api/sunat/comprobantes/1/emitir", null);
        Assert.Equal(HttpStatusCode.OK, emision.StatusCode);
        var doc = await LeerAsync(emision);
        Assert.Equal("aceptado", doc.GetProperty("estadoSunat").GetString());
        Assert.Equal("0", doc.GetProperty("codigoRespuesta").GetString());
        Assert.False(string.IsNullOrWhiteSpace(doc.GetProperty("hashCpe").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(doc.GetProperty("firmaSha256").GetString()));

        var repetida = await ventas.PostAsync("/api/sunat/comprobantes/1/emitir", null);
        Assert.Equal(HttpStatusCode.Conflict, repetida.StatusCode);

        var xmlResp = await ventas.GetAsync("/api/sunat/comprobantes/1/xml");
        Assert.Equal(HttpStatusCode.OK, xmlResp.StatusCode);
        var xml = await xmlResp.Content.ReadAsStringAsync();
        Assert.Contains("<Invoice", xml);
        Assert.Contains("<ds:Signature", xml);
        Assert.Contains("<ds:DigestValue>", xml);
        Assert.Contains("<ds:SignatureValue>", xml);
        Assert.Contains("20123456789", xml);

        var baja = await ventas.PostAsync("/api/sunat/comprobantes/1/baja", null);
        Assert.Equal(HttpStatusCode.OK, baja.StatusCode);
        Assert.Equal("baja_aceptada", (await LeerAsync(baja)).GetProperty("estadoSunat").GetString());

        var almacen = await ComoAsync("almacen", "almacen123");
        Assert.Equal(HttpStatusCode.Forbidden, (await almacen.PostAsync("/api/sunat/comprobantes/2/emitir", null)).StatusCode);
    }

    [Fact]
    public async Task DemoAmpliaTieneDatosEnTodosLosModulosYSePuedeReiniciar()
    {
        var admin = await ComoAsync("admin", "admin123");
        foreach (var ruta in new[]
        {
            "/api/clientes", "/api/proveedores", "/api/productos", "/api/pedidos-venta", "/api/comprobantes",
            "/api/ordenes-compra", "/api/vehiculos", "/api/empleados", "/api/tareas", "/api/finanzas/pagos",
            "/api/finanzas/cuentas-por-cobrar", "/api/finanzas/cuentas-por-pagar", "/api/requerimientos",
            "/api/devoluciones", "/api/stock/lotes", "/api/flota/eventos", "/api/rrhh/novedades", "/api/cierres",
            "/api/sunat/comprobantes", "/api/manufactura/ordenes", "/api/calidad/inspecciones",
        })
        {
            var respuesta = await LeerAsync(await admin.GetAsync(ruta));
            Assert.True(respuesta.GetArrayLength() > 0, $"Sin datos semilla en {ruta}");
        }

        var reinicio = await admin.PostAsync("/api/demo/reiniciar", null);
        Assert.Equal(HttpStatusCode.OK, reinicio.StatusCode);
        var requerimientos = await LeerAsync(await admin.GetAsync("/api/requerimientos"));
        Assert.True(requerimientos.GetArrayLength() > 0);

        var ventas = await ComoAsync("ventas", "ventas123");
        Assert.Equal(HttpStatusCode.Forbidden, (await ventas.PostAsync("/api/demo/reiniciar", null)).StatusCode);
    }

    public void Dispose()
    {
        _anonimo.Dispose();
        _fabrica.Dispose();
        try { Directory.Delete(_carpeta, recursive: true); } catch { }
    }
}
