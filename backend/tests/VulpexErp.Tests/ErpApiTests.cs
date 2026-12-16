using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace VulpexErp.Tests;

public sealed class ErpApiTests : IDisposable
{
    private readonly string _carpeta;
    private readonly WebApplicationFactory<Program> _fabrica;
    private readonly HttpClient _anonimo;

    public ErpApiTests()
    {
        _carpeta = Path.Combine(Path.GetTempPath(), "vulpex-erp-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_carpeta);
        var rutaDb = Path.Combine(_carpeta, "erp.db");
        _fabrica = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Erp:RutaBaseDatos"] = rutaDb,
                });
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
    public async Task LoginValidoYProtegidoPorTokenYRoles()
    {
        var mal = await _anonimo.PostAsJsonAsync("/api/auth/login", new { usuario = "admin", password = "mala" });
        Assert.Equal(HttpStatusCode.Unauthorized, mal.StatusCode);

        var sinToken = await _anonimo.GetAsync("/api/dashboard");
        Assert.Equal(HttpStatusCode.Unauthorized, sinToken.StatusCode);

        var admin = await ComoAsync("admin", "admin123");
        var perfil = await LeerAsync(await admin.GetAsync("/api/auth/perfil"));
        Assert.Equal("ADMINISTRADOR", perfil.GetProperty("rol").GetString());
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/usuarios")).StatusCode);

        var ventas = await ComoAsync("ventas", "ventas123");
        Assert.Equal(HttpStatusCode.Forbidden, (await ventas.GetAsync("/api/usuarios")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await ventas.GetAsync("/api/auditoria")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ventas.GetAsync("/api/clientes")).StatusCode);

        var almacen = await ComoAsync("almacen", "almacen123");
        var producto = new { codigo = "TST-999", nombre = "Producto prohibido", categoria = "Test", unidad = "und", precio = 10, costo = 5, stockMinimo = 1 };
        Assert.Equal(HttpStatusCode.Forbidden, (await ventas.PostAsJsonAsync("/api/productos", producto)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await almacen.PostAsJsonAsync("/api/productos", producto)).StatusCode);
    }

    [Fact]
    public async Task DashboardYReportesDevuelvenDatosYExportanCsv()
    {
        var gerencia = await ComoAsync("gerencia", "gerencia123");
        var dashboard = await LeerAsync(await gerencia.GetAsync("/api/dashboard"));
        var kpis = dashboard.GetProperty("kpis");
        Assert.True(kpis.GetProperty("ventasMes").GetDecimal() > 0);
        Assert.Equal(6, dashboard.GetProperty("ventasPorMes").GetArrayLength());
        Assert.True(dashboard.GetProperty("stockCritico").GetArrayLength() > 0);
        Assert.True(dashboard.GetProperty("alertas").GetArrayLength() > 0);

        var reportes = await LeerAsync(await gerencia.GetAsync("/api/reportes"));
        Assert.Equal(30, reportes.GetProperty("valorizacion").GetArrayLength());
        Assert.Equal(20, reportes.GetProperty("ventasPorCliente").GetArrayLength());
        Assert.True(reportes.GetProperty("asistencia").GetArrayLength() >= 6);
        Assert.True(reportes.GetProperty("produccion").GetArrayLength() >= 4);

        var csv = await gerencia.GetAsync("/api/reportes/export?tipo=inventario");
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        Assert.Equal("text/csv", csv.Content.Headers.ContentType?.MediaType);
        var texto = await csv.Content.ReadAsStringAsync();
        Assert.StartsWith("Codigo,Producto,Categoria", texto);
    }

    [Fact]
    public async Task ReportesExportanExcelYPdfYComprobantePdf()
    {
        var gerencia = await ComoAsync("gerencia", "gerencia123");
        var excel = await gerencia.GetAsync("/api/reportes/export?tipo=inventario&formato=excel");
        Assert.Equal(HttpStatusCode.OK, excel.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", excel.Content.Headers.ContentType?.MediaType);
        var bytesExcel = await excel.Content.ReadAsByteArrayAsync();
        Assert.True(bytesExcel.Length > 1000);
        Assert.Equal("PK", System.Text.Encoding.ASCII.GetString(bytesExcel, 0, 2));

        var pdf = await gerencia.GetAsync("/api/reportes/export?tipo=inventario&formato=pdf");
        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
        var bytesPdf = await pdf.Content.ReadAsByteArrayAsync();
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(bytesPdf, 0, 4));

        var comprobantePdf = await gerencia.GetAsync("/api/comprobantes/1/pdf");
        Assert.Equal(HttpStatusCode.OK, comprobantePdf.StatusCode);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(await comprobantePdf.Content.ReadAsByteArrayAsync(), 0, 4));
    }

    [Fact]
    public async Task FlujoVentaDespachoFacturacionYAnulacion()
    {
        var ventas = await ComoAsync("ventas", "ventas123");
        var stockAntes = await LeerAsync(await ventas.GetAsync("/api/stock?almacenId=1&q=MAT-001"));
        var cantidadAntes = stockAntes.EnumerateArray().First().GetProperty("cantidad").GetDecimal();

        var crear = await ventas.PostAsJsonAsync("/api/pedidos-venta", new
        {
            clienteId = 1,
            observacion = "Venta de prueba",
            lineas = new[] { new { productoId = 1, cantidad = 5m, precioUnitario = 20m } },
        });
        Assert.Equal(HttpStatusCode.OK, crear.StatusCode);
        var pedido = await LeerAsync(crear);
        var pedidoId = pedido.GetProperty("id").GetInt64();
        Assert.Equal("borrador", pedido.GetProperty("estado").GetString());
        Assert.Equal(100m, pedido.GetProperty("subtotal").GetDecimal());
        Assert.Equal(18m, pedido.GetProperty("igv").GetDecimal());
        Assert.Equal(118m, pedido.GetProperty("total").GetDecimal());

        var confirmar = await ventas.PostAsync($"/api/pedidos-venta/{pedidoId}/confirmar", null);
        Assert.Equal(HttpStatusCode.OK, confirmar.StatusCode);
        Assert.Equal("confirmado", (await LeerAsync(confirmar)).GetProperty("estado").GetString());

        var facturarAntes = await ventas.PostAsJsonAsync($"/api/comprobantes/desde-pedido/{pedidoId}", new { tipo = "factura" });
        Assert.Equal(HttpStatusCode.Conflict, facturarAntes.StatusCode);

        var despachar = await ventas.PostAsJsonAsync($"/api/pedidos-venta/{pedidoId}/despachar", new { almacenId = 1 });
        Assert.Equal(HttpStatusCode.OK, despachar.StatusCode);
        Assert.Equal("despachado", (await LeerAsync(despachar)).GetProperty("estado").GetString());

        var stockDespues = await LeerAsync(await ventas.GetAsync("/api/stock?almacenId=1&q=MAT-001"));
        Assert.Equal(cantidadAntes - 5m, stockDespues.EnumerateArray().First().GetProperty("cantidad").GetDecimal());

        var facturar = await ventas.PostAsJsonAsync($"/api/comprobantes/desde-pedido/{pedidoId}", new { tipo = "factura" });
        Assert.Equal(HttpStatusCode.OK, facturar.StatusCode);
        var comprobante = await LeerAsync(facturar);
        Assert.StartsWith("F001-", comprobante.GetProperty("numeroCompleto").GetString());
        Assert.Equal("emitido", comprobante.GetProperty("estado").GetString());

        var repetida = await ventas.PostAsJsonAsync($"/api/comprobantes/desde-pedido/{pedidoId}", new { tipo = "factura" });
        Assert.Equal(HttpStatusCode.Conflict, repetida.StatusCode);

        var anular = await ventas.PostAsync($"/api/comprobantes/{comprobante.GetProperty("id").GetInt64()}/anular", null);
        Assert.Equal(HttpStatusCode.OK, anular.StatusCode);
        Assert.Equal("anulado", (await LeerAsync(anular)).GetProperty("estado").GetString());
    }

    [Fact]
    public async Task DespachoConStockInsuficienteNoModificaStockNiEstado()
    {
        var ventas = await ComoAsync("ventas", "ventas123");
        var pedido = await LeerAsync(await ventas.PostAsJsonAsync("/api/pedidos-venta", new
        {
            clienteId = 2,
            lineas = new[] { new { productoId = 5, cantidad = 1000m } },
        }));
        var id = pedido.GetProperty("id").GetInt64();
        await ventas.PostAsync($"/api/pedidos-venta/{id}/confirmar", null);
        var stockAntes = (await LeerAsync(await ventas.GetAsync("/api/stock?almacenId=1&q=LLA-005"))).EnumerateArray().First().GetProperty("cantidad").GetDecimal();

        var despacho = await ventas.PostAsJsonAsync($"/api/pedidos-venta/{id}/despachar", new { almacenId = 1 });
        Assert.Equal(HttpStatusCode.Conflict, despacho.StatusCode);
        var error = await LeerAsync(despacho);
        Assert.Equal("stock-insuficiente", error.GetProperty("error").GetString());

        var detalle = await LeerAsync(await ventas.GetAsync($"/api/pedidos-venta/{id}"));
        Assert.Equal("confirmado", detalle.GetProperty("estado").GetString());
        var stockDespues = (await LeerAsync(await ventas.GetAsync("/api/stock?almacenId=1&q=LLA-005"))).EnumerateArray().First().GetProperty("cantidad").GetDecimal();
        Assert.Equal(stockAntes, stockDespues);

        var anular = await ventas.PostAsync($"/api/pedidos-venta/{id}/anular", null);
        Assert.Equal(HttpStatusCode.OK, anular.StatusCode);
        Assert.Equal("anulado", (await LeerAsync(anular)).GetProperty("estado").GetString());
    }

    [Fact]
    public async Task CompraRecepcionYAnulacion()
    {
        var logistica = await ComoAsync("logistica", "logistica123");
        var almacen = await ComoAsync("almacen", "almacen123");
        var stockAntes = (await LeerAsync(await logistica.GetAsync("/api/stock?almacenId=1&q=REP-006"))).EnumerateArray().First().GetProperty("cantidad").GetDecimal();

        var crear = await logistica.PostAsJsonAsync("/api/ordenes-compra", new
        {
            proveedorId = 2,
            lineas = new[] { new { productoId = 6, cantidad = 10m, costoUnitario = 70m } },
        });
        Assert.Equal(HttpStatusCode.OK, crear.StatusCode);
        var orden = await LeerAsync(crear);
        var id = orden.GetProperty("id").GetInt64();
        Assert.Equal("pendiente", orden.GetProperty("estado").GetString());
        Assert.Equal(700m, orden.GetProperty("subtotal").GetDecimal());

        var recibir = await almacen.PostAsJsonAsync($"/api/ordenes-compra/{id}/recibir", new { almacenId = 1 });
        Assert.Equal(HttpStatusCode.OK, recibir.StatusCode);
        Assert.Equal("recibida", (await LeerAsync(recibir)).GetProperty("estado").GetString());
        var stockDespues = (await LeerAsync(await almacen.GetAsync("/api/stock?almacenId=1&q=REP-006"))).EnumerateArray().First().GetProperty("cantidad").GetDecimal();
        Assert.Equal(stockAntes + 10m, stockDespues);

        Assert.Equal(HttpStatusCode.Conflict, (await almacen.PostAsJsonAsync($"/api/ordenes-compra/{id}/recibir", new { almacenId = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await logistica.PostAsync($"/api/ordenes-compra/{id}/anular", null)).StatusCode);

        var crearOtra = await LeerAsync(await logistica.PostAsJsonAsync("/api/ordenes-compra", new
        {
            proveedorId = 1,
            lineas = new[] { new { productoId = 3, cantidad = 2m } },
        }));
        var anular = await logistica.PostAsync($"/api/ordenes-compra/{crearOtra.GetProperty("id").GetInt64()}/anular", null);
        Assert.Equal(HttpStatusCode.OK, anular.StatusCode);
        Assert.Equal("anulada", (await LeerAsync(anular)).GetProperty("estado").GetString());
    }

    [Fact]
    public async Task MovimientosStockTransferenciaYAjuste()
    {
        var almacen = await ComoAsync("almacen", "almacen123");
        var inicial = (await LeerAsync(await almacen.GetAsync("/api/stock?almacenId=1&q=REP-003"))).EnumerateArray().First().GetProperty("cantidad").GetDecimal();

        var entrada = await almacen.PostAsJsonAsync("/api/stock/movimientos", new
        {
            productoId = 3, almacenId = 1, tipo = "entrada", cantidad = 7m, motivo = "Compra directa",
        });
        Assert.Equal(HttpStatusCode.OK, entrada.StatusCode);
        var despuesEntrada = (await LeerAsync(await almacen.GetAsync("/api/stock?almacenId=1&q=REP-003"))).EnumerateArray().First().GetProperty("cantidad").GetDecimal();
        Assert.Equal(inicial + 7m, despuesEntrada);

        var transferir = await almacen.PostAsJsonAsync("/api/stock/transferir", new
        {
            productoId = 3, almacenOrigenId = 1, almacenDestinoId = 2, cantidad = 4m, motivo = "Traslado a planta",
        });
        Assert.Equal(HttpStatusCode.OK, transferir.StatusCode);
        var trasStock1 = (await LeerAsync(await almacen.GetAsync("/api/stock?almacenId=1&q=REP-003"))).EnumerateArray().First().GetProperty("cantidad").GetDecimal();
        Assert.Equal(despuesEntrada - 4m, trasStock1);

        var salidaMala = await almacen.PostAsJsonAsync("/api/stock/movimientos", new
        {
            productoId = 3, almacenId = 1, tipo = "salida", cantidad = 99999m, motivo = "Prueba",
        });
        Assert.Equal(HttpStatusCode.Conflict, salidaMala.StatusCode);

        var ajuste = await almacen.PostAsJsonAsync("/api/stock/movimientos", new
        {
            productoId = 3, almacenId = 1, tipo = "ajuste", cantidad = 10m, motivo = "Conteo físico",
        });
        Assert.Equal(HttpStatusCode.OK, ajuste.StatusCode);
        var trasAjuste = (await LeerAsync(await almacen.GetAsync("/api/stock?almacenId=1&q=REP-003"))).EnumerateArray().First().GetProperty("cantidad").GetDecimal();
        Assert.Equal(10m, trasAjuste);

        var kardex = await LeerAsync(await almacen.GetAsync("/api/stock/movimientos?productoId=3&limite=20"));
        Assert.True(kardex.GetArrayLength() >= 4);

        var ventas = await ComoAsync("ventas", "ventas123");
        Assert.Equal(HttpStatusCode.Forbidden, (await ventas.PostAsJsonAsync("/api/stock/movimientos", new
        {
            productoId = 3, almacenId = 1, tipo = "entrada", cantidad = 1m, motivo = "No permitido",
        })).StatusCode);
    }

    [Fact]
    public async Task OperacionesMantenimientoProduccionLaboratorioYTareas()
    {
        var operaciones = await ComoAsync("operaciones", "operaciones123");

        var mantenimiento = await operaciones.PostAsJsonAsync("/api/mantenimientos", new
        {
            vehiculoId = 2, tipo = "preventivo", descripcion = "Cambio de aceite y filtros", costo = 450m,
        });
        Assert.Equal(HttpStatusCode.OK, mantenimiento.StatusCode);
        var mant = await LeerAsync(mantenimiento);
        Assert.Equal("abierto", mant.GetProperty("estado").GetString());
        var vehiculos = await LeerAsync(await operaciones.GetAsync("/api/vehiculos"));
        var cargador = vehiculos.EnumerateArray().First(v => v.GetProperty("placa").GetString() == "ABC-102");
        Assert.Equal("en_taller", cargador.GetProperty("estado").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await operaciones.PostAsJsonAsync("/api/mantenimientos", new { vehiculoId = 2, tipo = "correctivo", descripcion = "Otro" })).StatusCode);

        var cerrar = await operaciones.PostAsJsonAsync($"/api/mantenimientos/{mant.GetProperty("id").GetInt64()}/cerrar", new { costo = 500m });
        Assert.Equal(HttpStatusCode.OK, cerrar.StatusCode);
        Assert.Equal("cerrado", (await LeerAsync(cerrar)).GetProperty("estado").GetString());

        var orden = await LeerAsync(await operaciones.PostAsJsonAsync("/api/manufactura/ordenes", new
        {
            productoId = 2, cantidadPlanificada = 10m, responsable = "Ana Quispe", observacion = "Orden de prueba",
        }));
        Assert.StartsWith("OP-", orden.GetProperty("numero").GetString());
        var ordenId = orden.GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.OK, (await operaciones.PostAsync($"/api/manufactura/ordenes/{ordenId}/iniciar", null)).StatusCode);
        var terminada = await LeerAsync(await operaciones.PostAsJsonAsync($"/api/manufactura/ordenes/{ordenId}/terminar", new { cantidadProducida = 9m, merma = 1m, observacion = "Cierre de lote" }));
        Assert.Equal("terminada", terminada.GetProperty("estado").GetString());
        Assert.Equal(9m, terminada.GetProperty("cantidadProducida").GetDecimal());

        var inspeccion = await operaciones.PostAsJsonAsync("/api/calidad/inspecciones", new
        {
            ordenId, productoId = 2, muestra = "M-100", resultado = "aprobado", observacion = "Conforme", responsable = "Carla Núñez",
        });
        Assert.Equal(HttpStatusCode.OK, inspeccion.StatusCode);
        Assert.Equal("aprobado", (await LeerAsync(inspeccion)).GetProperty("resultado").GetString());

        var tarea = await LeerAsync(await operaciones.PostAsJsonAsync("/api/tareas", new
        {
            titulo = "Tarea de prueba", descripcion = "Demo", responsableId = 1, prioridad = "alta", fechaLimite = "2026-12-31",
        }));
        var tareaId = tarea.GetProperty("id").GetInt64();
        var actualizada = await operaciones.PutAsJsonAsync($"/api/tareas/{tareaId}", new { estado = "completada" });
        Assert.Equal(HttpStatusCode.OK, actualizada.StatusCode);
        Assert.Equal("completada", (await LeerAsync(actualizada)).GetProperty("estado").GetString());

        var rrhh = await ComoAsync("rrhh", "rrhh123");
        Assert.Equal(HttpStatusCode.Forbidden, (await rrhh.PostAsJsonAsync("/api/manufactura/ordenes", new { productoId = 1, cantidadPlanificada = 1m })).StatusCode);
    }

    [Fact]
    public async Task RrhhEmpleadosYAsistenciaUpsert()
    {
        var rrhh = await ComoAsync("rrhh", "rrhh123");
        var empleado = await LeerAsync(await rrhh.PostAsJsonAsync("/api/empleados", new
        {
            documento = "40999888", nombre = "Nuevo Empleado", cargo = "Analista", area = "Planta", sueldo = 2500m,
        }));
        var id = empleado.GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.Conflict, (await rrhh.PostAsJsonAsync("/api/empleados", new { documento = "40999888", nombre = "Duplicado", cargo = "X", area = "Y" })).StatusCode);

        var hoy = DateTime.UtcNow.ToString("yyyy-MM-dd");
        var primera = await rrhh.PostAsJsonAsync("/api/asistencias", new { empleadoId = id, fecha = hoy, estado = "presente", horas = 8m });
        Assert.Equal(HttpStatusCode.OK, primera.StatusCode);
        var segunda = await rrhh.PostAsJsonAsync("/api/asistencias", new { empleadoId = id, fecha = hoy, estado = "falta", horas = 0m, observacion = "Actualizado" });
        Assert.Equal(HttpStatusCode.OK, segunda.StatusCode);
        var asistencia = await LeerAsync(segunda);
        Assert.Equal("falta", asistencia.GetProperty("estado").GetString());

        var asistencias = await LeerAsync(await rrhh.GetAsync($"/api/asistencias?fecha={hoy}"));
        Assert.Single(asistencias.EnumerateArray(), a => a.GetProperty("empleadoId").GetInt64() == id);

        var activo = await rrhh.PutAsJsonAsync($"/api/empleados/{id}", new
        {
            documento = "40999888", nombre = "Nuevo Empleado", cargo = "Analista Senior", area = "Planta", sueldo = 2700m, activo = false,
        });
        Assert.Equal(HttpStatusCode.OK, activo.StatusCode);
        Assert.Equal(0, (await LeerAsync(activo)).GetProperty("activo").GetInt32());
    }

    [Fact]
    public async Task AdministracionUsuariosParametrosYAuditoria()
    {
        var admin = await ComoAsync("admin", "admin123");
        var usuario = await LeerAsync(await admin.PostAsJsonAsync("/api/usuarios", new
        {
            usuario = "auditor", nombre = "Usuario Auditor", rol = "GERENCIA", password = "auditor123",
        }));
        var id = usuario.GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync("/api/usuarios", new { usuario = "auditor", nombre = "X", rol = "GERENCIA", password = "auditor123" })).StatusCode);

        var actualizado = await admin.PutAsJsonAsync($"/api/usuarios/{id}", new { nombre = "Auditor Actualizado", rol = "RRHH", activo = true });
        Assert.Equal(HttpStatusCode.OK, actualizado.StatusCode);
        Assert.Equal("RRHH", (await LeerAsync(actualizado)).GetProperty("rol").GetString());

        var protegido = await admin.PutAsJsonAsync("/api/usuarios/1", new { nombre = "Admin", rol = "VENTAS", activo = true });
        Assert.Equal(HttpStatusCode.Conflict, protegido.StatusCode);

        var parametro = await admin.PutAsJsonAsync("/api/parametros/moneda", new { valor = "PEN" });
        Assert.Equal(HttpStatusCode.OK, parametro.StatusCode);
        Assert.Equal("PEN", (await LeerAsync(parametro)).GetProperty("valor").GetString());

        var auditoria = await LeerAsync(await admin.GetAsync("/api/auditoria?limite=50"));
        Assert.True(auditoria.GetArrayLength() > 0);
        Assert.Contains(auditoria.EnumerateArray(), a => a.GetProperty("accion").GetString() == "CREAR");
    }

    [Fact]
    public async Task CatalogosValidanDuplicadosYActualizan()
    {
        var ventas = await ComoAsync("ventas", "ventas123");
        var cliente = await LeerAsync(await ventas.PostAsJsonAsync("/api/clientes", new
        {
            documento = "20999999999", nombre = "Cliente Nuevo S.A.", contacto = "Ana", telefono = "999", email = "ana@demo", direccion = "Av. Demo 1",
        }));
        var id = cliente.GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.Conflict, (await ventas.PostAsJsonAsync("/api/clientes", new { documento = "20999999999", nombre = "Otro" })).StatusCode);

        var editado = await ventas.PutAsJsonAsync($"/api/clientes/{id}", new
        {
            documento = "20999999999", nombre = "Cliente Nuevo Editado S.A.", contacto = "Luis", telefono = "888", email = "luis@demo", direccion = "Av. Demo 2",
        });
        Assert.Equal(HttpStatusCode.OK, editado.StatusCode);
        Assert.Equal("Cliente Nuevo Editado S.A.", (await LeerAsync(editado)).GetProperty("nombre").GetString());

        var logistica = await ComoAsync("logistica", "logistica123");
        var proveedor = await LeerAsync(await logistica.PostAsJsonAsync("/api/proveedores", new
        {
            ruc = "20988888888", nombre = "Proveedor Nuevo", contacto = "Eva", telefono = "777", email = "eva@demo",
        }));
        Assert.Equal("Proveedor Nuevo", proveedor.GetProperty("nombre").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await logistica.PostAsJsonAsync("/api/proveedores", new { ruc = "20988888888", nombre = "Otro" })).StatusCode);

        var admin = await ComoAsync("admin", "admin123");
        var almacen = await LeerAsync(await admin.PostAsJsonAsync("/api/almacenes", new { nombre = "Almacén Norte", ubicacion = "Sede Norte" }));
        Assert.Equal("Almacén Norte", almacen.GetProperty("nombre").GetString());
    }

    [Fact]
    public async Task ValorizacionInventarioUsaCostoPromedioPonderado()
    {
        var logistica = await ComoAsync("logistica", "logistica123");
        var almacen = await ComoAsync("almacen", "almacen123");
        var gerencia = await ComoAsync("gerencia", "gerencia123");

        var inicial = (await LeerAsync(await almacen.GetAsync("/api/stock?almacenId=1&q=MAT-001"))).EnumerateArray().First();
        Assert.Equal(120m, inicial.GetProperty("cantidad").GetDecimal());
        Assert.Equal(8.2m, inicial.GetProperty("costoPromedio").GetDecimal());
        Assert.Equal(984m, inicial.GetProperty("valorCosto").GetDecimal());

        var crear = await logistica.PostAsJsonAsync("/api/ordenes-compra", new
        {
            proveedorId = 1,
            lineas = new[] { new { productoId = 1, cantidad = 80m, costoUnitario = 12.2m } },
        });
        Assert.Equal(HttpStatusCode.OK, crear.StatusCode);
        var ordenId = (await LeerAsync(crear)).GetProperty("id").GetInt64();
        var recibir = await almacen.PostAsJsonAsync($"/api/ordenes-compra/{ordenId}/recibir", new { almacenId = 1 });
        Assert.Equal(HttpStatusCode.OK, recibir.StatusCode);

        var trasCompra = (await LeerAsync(await almacen.GetAsync("/api/stock?almacenId=1&q=MAT-001"))).EnumerateArray().First();
        Assert.Equal(200m, trasCompra.GetProperty("cantidad").GetDecimal());
        Assert.Equal(9.8m, trasCompra.GetProperty("costoPromedio").GetDecimal());
        Assert.Equal(1960m, trasCompra.GetProperty("valorCosto").GetDecimal());

        var transferir = await almacen.PostAsJsonAsync("/api/stock/transferir", new
        {
            productoId = 1, almacenOrigenId = 1, almacenDestinoId = 2, cantidad = 20m, motivo = "Traslado a costo promedio",
        });
        Assert.Equal(HttpStatusCode.OK, transferir.StatusCode);

        var origen = (await LeerAsync(await almacen.GetAsync("/api/stock?almacenId=1&q=MAT-001"))).EnumerateArray().First();
        Assert.Equal(180m, origen.GetProperty("cantidad").GetDecimal());
        Assert.Equal(9.8m, origen.GetProperty("costoPromedio").GetDecimal());
        Assert.Equal(1764m, origen.GetProperty("valorCosto").GetDecimal());

        var destino = (await LeerAsync(await almacen.GetAsync("/api/stock?almacenId=2&q=MAT-001"))).EnumerateArray().First();
        Assert.Equal(55m, destino.GetProperty("cantidad").GetDecimal());
        Assert.Equal(8.7818m, decimal.Round(destino.GetProperty("costoPromedio").GetDecimal(), 4));
        Assert.Equal(483m, destino.GetProperty("valorCosto").GetDecimal());

        var reportes = await LeerAsync(await gerencia.GetAsync("/api/reportes"));
        var fila = reportes.GetProperty("valorizacion").EnumerateArray().First(f => f.GetProperty("codigo").GetString() == "MAT-001");
        Assert.Equal(235m, fila.GetProperty("stockTotal").GetDecimal());
        Assert.Equal(2247m, fila.GetProperty("valorCosto").GetDecimal());
        Assert.Equal(9.5617m, decimal.Round(fila.GetProperty("costo").GetDecimal(), 4));
    }

    public void Dispose()
    {
        _anonimo.Dispose();
        _fabrica.Dispose();
        try { Directory.Delete(_carpeta, recursive: true); } catch { }
    }
}
