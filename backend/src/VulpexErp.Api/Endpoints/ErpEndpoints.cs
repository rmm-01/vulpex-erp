using System.Security.Claims;
using VulpexErp.Api.Models;
using VulpexErp.Api.Security;
using VulpexErp.Api.Services;

namespace VulpexErp.Api.Endpoints;

public static class ErpEndpoints
{
    private static long ActorId(HttpContext ctx) => ctx.User.UsuarioId();
    private static string Actor(HttpContext ctx) => ctx.User.NombreUsuario();

    public static void MapErpEndpoints(this WebApplication app)
    {
        app.MapPost("/api/demo/reiniciar", (VulpexErp.Api.Data.ErpDatabase db) =>
        {
            db.Reiniciar();
            return Results.Ok(new { ok = true, mensaje = "Datos de demostración restablecidos." });
        }).RequireAuthorization("Admin");

        app.MapGet("/api/salud", async (VulpexErp.Api.Data.ErpDatabase db) =>
        {
            var fila = await db.QueryOneAsync("SELECT COUNT(*) AS tablas FROM sqlite_master WHERE type = 'table'");
            return Results.Ok(new
            {
                ok = true,
                servicio = "Vulpex ERP",
                version = "1.0.0",
                esquema = await db.UltimaMigracionAsync(),
                tablas = fila?["tablas"],
            });
        });

        // Autenticación y administración
        app.MapPost("/api/auth/login", async (HttpContext ctx, LoginRequest peticion, AuthService auth) =>
            Results.Ok(await auth.LoginAsync(peticion.Usuario, peticion.Password, ctx.Connection.RemoteIpAddress?.ToString())));

        app.MapGet("/api/auth/perfil", (HttpContext ctx) => Results.Ok(new
        {
            id = ActorId(ctx),
            usuario = ctx.User.Identity?.Name,
            nombre = ctx.User.FindFirstValue("nombre"),
            rol = ctx.User.FindFirstValue(ClaimTypes.Role),
        })).RequireAuthorization();

        app.MapGet("/api/usuarios", async (AuthService auth) => Results.Ok(await auth.ListarUsuariosAsync())).RequireAuthorization("Admin");
        app.MapGet("/api/usuarios/resumen", async (AuthService auth) => Results.Ok(await auth.ListarUsuariosAsync())).RequireAuthorization();
        app.MapPost("/api/usuarios", async (HttpContext ctx, UsuarioRequest peticion, AuthService auth) =>
            Results.Ok(await auth.CrearUsuarioAsync(peticion, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Admin");
        app.MapPut("/api/usuarios/{id:long}", async (HttpContext ctx, long id, UsuarioRequest peticion, AuthService auth) =>
            Results.Ok(await auth.ActualizarUsuarioAsync(id, peticion, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Admin");
        app.MapGet("/api/parametros", async (AuthService auth) => Results.Ok(await auth.ListarParametrosAsync())).RequireAuthorization("Admin");
        app.MapPut("/api/parametros/{clave}", async (HttpContext ctx, string clave, ParametroRequest peticion, AuthService auth) =>
            Results.Ok(await auth.ActualizarParametroAsync(clave, peticion.Valor, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Admin");
        app.MapGet("/api/auditoria", async (AuditoriaService auditoria, string? entidad, int? limite) =>
            Results.Ok(await auditoria.ListarAsync(entidad, limite ?? 100))).RequireAuthorization("Admin");

        // Catálogos
        app.MapGet("/api/clientes", async (CatalogosService catalogos, string? q, int? limite, int? desplazamiento) => Results.Ok(await catalogos.ListarClientesAsync(q, limite ?? 200, desplazamiento ?? 0))).RequireAuthorization();
        app.MapPost("/api/clientes", async (HttpContext ctx, ClienteRequest peticion, CatalogosService catalogos) =>
            Results.Ok(await catalogos.CrearClienteAsync(peticion, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Comercial");
        app.MapPut("/api/clientes/{id:long}", async (HttpContext ctx, long id, ClienteRequest peticion, CatalogosService catalogos) =>
            Results.Ok(await catalogos.ActualizarClienteAsync(id, peticion, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Comercial");

        app.MapGet("/api/proveedores", async (CatalogosService catalogos, string? q, int? limite, int? desplazamiento) => Results.Ok(await catalogos.ListarProveedoresAsync(q, limite ?? 200, desplazamiento ?? 0))).RequireAuthorization();
        app.MapPost("/api/proveedores", async (HttpContext ctx, ProveedorRequest peticion, CatalogosService catalogos) =>
            Results.Ok(await catalogos.CrearProveedorAsync(peticion, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Logistica");
        app.MapPut("/api/proveedores/{id:long}", async (HttpContext ctx, long id, ProveedorRequest peticion, CatalogosService catalogos) =>
            Results.Ok(await catalogos.ActualizarProveedorAsync(id, peticion, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Logistica");

        app.MapGet("/api/productos", async (CatalogosService catalogos, string? q, int? limite, int? desplazamiento) => Results.Ok(await catalogos.ListarProductosAsync(q, limite ?? 200, desplazamiento ?? 0))).RequireAuthorization();
        app.MapPost("/api/productos", async (HttpContext ctx, ProductoRequest peticion, CatalogosService catalogos) =>
            Results.Ok(await catalogos.CrearProductoAsync(peticion, ActorId(ctx), Actor(ctx)))).RequireAuthorization("CatalogoProductos");
        app.MapPut("/api/productos/{id:long}", async (HttpContext ctx, long id, ProductoRequest peticion, CatalogosService catalogos) =>
            Results.Ok(await catalogos.ActualizarProductoAsync(id, peticion, ActorId(ctx), Actor(ctx)))).RequireAuthorization("CatalogoProductos");
        app.MapGet("/api/almacenes", async (CatalogosService catalogos) => Results.Ok(await catalogos.ListarAlmacenesAsync())).RequireAuthorization();
        app.MapPost("/api/almacenes", async (HttpContext ctx, AlmacenRequest peticion, CatalogosService catalogos) =>
            Results.Ok(await catalogos.CrearAlmacenAsync(peticion, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Admin");

        // Inventario y kardex
        app.MapGet("/api/stock", async (InventarioService inv, long? almacenId, string? q, int? limite, int? desplazamiento) =>
            Results.Ok(await inv.ListarStockAsync(almacenId, q, limite ?? 200, desplazamiento ?? 0))).RequireAuthorization();
        app.MapGet("/api/stock/movimientos", async (InventarioService inv, long? productoId, long? almacenId, int? limite, int? desplazamiento) =>
            Results.Ok(await inv.ListarMovimientosAsync(productoId, almacenId, limite ?? 100, desplazamiento ?? 0))).RequireAuthorization();
        app.MapPost("/api/stock/movimientos", async (HttpContext ctx, MovimientoRequest peticion, InventarioService inv) =>
            Results.Ok(await inv.RegistrarMovimientoAsync(peticion, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Almacen");
        app.MapPost("/api/stock/transferir", async (HttpContext ctx, TransferenciaRequest peticion, InventarioService inv) =>
            Results.Ok(await inv.TransferirAsync(peticion, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Almacen");

        // Comercial: pedidos de venta
        app.MapGet("/api/pedidos-venta", async (VentasService ventas, string? estado, string? q, int? limite, int? desplazamiento) =>
            Results.Ok(await ventas.ListarPedidosAsync(estado, q, limite ?? 200, desplazamiento ?? 0))).RequireAuthorization();
        app.MapGet("/api/pedidos-venta/{id:long}", async (long id, VentasService ventas) =>
            Results.Ok(await ventas.ObtenerPedidoAsync(id))).RequireAuthorization();
        app.MapPost("/api/pedidos-venta", async (HttpContext ctx, PedidoRequest peticion, VentasService ventas) =>
            Results.Ok(await ventas.CrearPedidoAsync(peticion, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Comercial");
        app.MapPost("/api/pedidos-venta/{id:long}/confirmar", async (HttpContext ctx, long id, VentasService ventas) =>
            Results.Ok(await ventas.ConfirmarPedidoAsync(id, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Comercial");
        app.MapPost("/api/pedidos-venta/{id:long}/despachar", async (HttpContext ctx, long id, DespachoRequest peticion, VentasService ventas) =>
            Results.Ok(await ventas.DespacharPedidoAsync(id, peticion.AlmacenId, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Despacho");
        app.MapPost("/api/pedidos-venta/{id:long}/anular", async (HttpContext ctx, long id, VentasService ventas) =>
            Results.Ok(await ventas.AnularPedidoAsync(id, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Comercial");

        // Facturación interna
        app.MapGet("/api/comprobantes", async (VentasService ventas, string? estado, string? tipo, string? q, int? limite, int? desplazamiento) =>
            Results.Ok(await ventas.ListarComprobantesAsync(estado, tipo, q, limite ?? 200, desplazamiento ?? 0))).RequireAuthorization();
        app.MapGet("/api/series", async (VentasService ventas) => Results.Ok(await ventas.ListarSeriesAsync())).RequireAuthorization();
        app.MapPost("/api/comprobantes/desde-pedido/{pedidoId:long}", async (HttpContext ctx, long pedidoId, ComprobanteRequest? peticion, VentasService ventas) =>
            Results.Ok(await ventas.EmitirComprobanteAsync(pedidoId, peticion?.Tipo, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Comercial");
        app.MapPost("/api/comprobantes/{id:long}/anular", async (HttpContext ctx, long id, VentasService ventas) =>
            Results.Ok(await ventas.AnularComprobanteAsync(id, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Comercial");

        // Compras
        app.MapGet("/api/ordenes-compra", async (ComprasService compras, string? estado, string? q, int? limite, int? desplazamiento) =>
            Results.Ok(await compras.ListarOrdenesAsync(estado, q, limite ?? 200, desplazamiento ?? 0))).RequireAuthorization();
        app.MapGet("/api/ordenes-compra/{id:long}", async (long id, ComprasService compras) =>
            Results.Ok(await compras.ObtenerOrdenAsync(id))).RequireAuthorization();
        app.MapPost("/api/ordenes-compra", async (HttpContext ctx, OrdenCompraRequest peticion, ComprasService compras) =>
            Results.Ok(await compras.CrearOrdenAsync(peticion, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Logistica");
        app.MapPost("/api/ordenes-compra/{id:long}/recibir", async (HttpContext ctx, long id, RecepcionRequest peticion, ComprasService compras) =>
            Results.Ok(await compras.RecibirOrdenAsync(id, peticion.AlmacenId, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Recepcion");
        app.MapPost("/api/ordenes-compra/{id:long}/anular", async (HttpContext ctx, long id, ComprasService compras) =>
            Results.Ok(await compras.AnularOrdenAsync(id, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Logistica");

        // Flota y mantenimiento
        app.MapGet("/api/vehiculos", async (OperacionesService ops) => Results.Ok(await ops.ListarVehiculosAsync())).RequireAuthorization();
        app.MapPost("/api/vehiculos", async (HttpContext ctx, VehiculoRequest peticion, OperacionesService ops) =>
            Results.Ok(await ops.CrearVehiculoAsync(peticion, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Operaciones");
        app.MapPut("/api/vehiculos/{id:long}", async (HttpContext ctx, long id, VehiculoRequest peticion, OperacionesService ops) =>
            Results.Ok(await ops.ActualizarVehiculoAsync(id, peticion, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Operaciones");
        app.MapGet("/api/mantenimientos", async (OperacionesService ops, long? vehiculoId) =>
            Results.Ok(await ops.ListarMantenimientosAsync(vehiculoId))).RequireAuthorization();
        app.MapPost("/api/mantenimientos", async (HttpContext ctx, MantenimientoRequest peticion, OperacionesService ops) =>
            Results.Ok(await ops.CrearMantenimientoAsync(peticion, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Operaciones");
        app.MapPost("/api/mantenimientos/{id:long}/cerrar", async (HttpContext ctx, long id, CerrarMantenimientoRequest? peticion, OperacionesService ops) =>
            Results.Ok(await ops.CerrarMantenimientoAsync(id, peticion?.Costo, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Operaciones");

                // Manufactura (órdenes de producción) y calidad
        app.MapGet("/api/manufactura/ordenes", async (ManufacturaService manufactura, string? estado) =>
            Results.Ok(await manufactura.ListarOrdenesAsync(estado))).RequireAuthorization();
        app.MapPost("/api/manufactura/ordenes", async (HttpContext ctx, OrdenProduccionRequest peticion, ManufacturaService manufactura) =>
            Results.Ok(await manufactura.CrearOrdenAsync(peticion, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Operaciones");
        app.MapPost("/api/manufactura/ordenes/{id:long}/iniciar", async (HttpContext ctx, long id, ManufacturaService manufactura) =>
            Results.Ok(await manufactura.IniciarOrdenAsync(id, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Operaciones");
        app.MapPost("/api/manufactura/ordenes/{id:long}/terminar", async (HttpContext ctx, long id, TerminarOrdenRequest peticion, ManufacturaService manufactura) =>
            Results.Ok(await manufactura.TerminarOrdenAsync(id, peticion, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Operaciones");
        app.MapGet("/api/calidad/inspecciones", async (ManufacturaService manufactura) =>
            Results.Ok(await manufactura.ListarInspeccionesAsync())).RequireAuthorization();
        app.MapPost("/api/calidad/inspecciones", async (HttpContext ctx, InspeccionCalidadRequest peticion, ManufacturaService manufactura) =>
            Results.Ok(await manufactura.CrearInspeccionAsync(peticion, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Operaciones");

        // SUNAT simulada: XML UBL, firma XMLDSig-like RSA-SHA256 y CDR simulado
        app.MapGet("/api/sunat/estado", async (SunatService sunat) => Results.Ok(await sunat.EstadoAsync())).RequireAuthorization();
        app.MapGet("/api/sunat/comprobantes", async (SunatService sunat) => Results.Ok(await sunat.ListarComprobantesAsync())).RequireAuthorization();
        app.MapPost("/api/sunat/comprobantes/{id:long}/emitir", async (HttpContext ctx, long id, SunatService sunat) =>
            Results.Ok(await sunat.EmitirAsync(id, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Comercial");
        app.MapGet("/api/sunat/comprobantes/{id:long}/xml", async (long id, SunatService sunat) =>
        {
            var xml = await sunat.ObtenerXmlAsync(id);
            return Results.File(System.Text.Encoding.UTF8.GetBytes(xml), "application/xml; charset=utf-8", $"comprobante-{id}.xml");
        }).RequireAuthorization();
        app.MapPost("/api/sunat/comprobantes/{id:long}/baja", async (HttpContext ctx, long id, SunatService sunat) =>
            Results.Ok(await sunat.DarBajaAsync(id, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Comercial");

        // RRHH y asistencia
        app.MapGet("/api/empleados", async (RrhhService rrhh, string? q) => Results.Ok(await rrhh.ListarEmpleadosAsync(q))).RequireAuthorization();
        app.MapPost("/api/empleados", async (HttpContext ctx, EmpleadoRequest peticion, RrhhService rrhh) =>
            Results.Ok(await rrhh.CrearEmpleadoAsync(peticion, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Rrhh");
        app.MapPut("/api/empleados/{id:long}", async (HttpContext ctx, long id, EmpleadoRequest peticion, RrhhService rrhh) =>
            Results.Ok(await rrhh.ActualizarEmpleadoAsync(id, peticion, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Rrhh");
        app.MapGet("/api/asistencias", async (RrhhService rrhh, string? fecha) => Results.Ok(await rrhh.ListarAsistenciasAsync(fecha))).RequireAuthorization();
        app.MapPost("/api/asistencias", async (HttpContext ctx, AsistenciaRequest peticion, RrhhService rrhh) =>
            Results.Ok(await rrhh.RegistrarAsistenciaAsync(peticion, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Rrhh");

        // Tareas
        app.MapGet("/api/tareas", async (OperacionesService ops, string? estado) => Results.Ok(await ops.ListarTareasAsync(estado))).RequireAuthorization();
        app.MapPost("/api/tareas", async (HttpContext ctx, TareaRequest peticion, OperacionesService ops) =>
            Results.Ok(await ops.CrearTareaAsync(peticion, ActorId(ctx), Actor(ctx)))).RequireAuthorization();
        app.MapPut("/api/tareas/{id:long}", async (HttpContext ctx, long id, TareaRequest peticion, OperacionesService ops) =>
            Results.Ok(await ops.ActualizarTareaAsync(id, peticion, ActorId(ctx), Actor(ctx)))).RequireAuthorization();

        // Finanzas: CxC, CxP, pagos parciales y notas de crédito/débito
        app.MapGet("/api/finanzas/resumen", async (FinanzasService finanzas) => Results.Ok(await finanzas.ResumenAsync())).RequireAuthorization();
        app.MapGet("/api/finanzas/cuentas-por-cobrar", async (FinanzasService finanzas) => Results.Ok(await finanzas.CuentasPorCobrarAsync())).RequireAuthorization();
        app.MapGet("/api/finanzas/cuentas-por-pagar", async (FinanzasService finanzas) => Results.Ok(await finanzas.CuentasPorPagarAsync())).RequireAuthorization();
        app.MapGet("/api/finanzas/pagos", async (FinanzasService finanzas) => Results.Ok(await finanzas.ListarPagosAsync())).RequireAuthorization();
        app.MapPost("/api/finanzas/pagos", async (HttpContext ctx, PagoRequest peticion, FinanzasService finanzas) =>
            Results.Ok(await finanzas.RegistrarPagoAsync(peticion, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Finanzas");
        app.MapPost("/api/comprobantes/{id:long}/notas", async (HttpContext ctx, long id, NotaComprobanteRequest peticion, FinanzasService finanzas) =>
            Results.Ok(await finanzas.RegistrarNotaAsync(id, peticion, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Comercial");

        // Requerimientos de compra con aprobación y segregación de funciones
        app.MapGet("/api/requerimientos", async (ComprasService compras, string? estado) =>
            Results.Ok(await compras.ListarRequerimientosAsync(estado))).RequireAuthorization();
        app.MapPost("/api/requerimientos", async (HttpContext ctx, RequerimientoRequest peticion, ComprasService compras) =>
            Results.Ok(await compras.CrearRequerimientoAsync(peticion, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Logistica");
        app.MapPost("/api/requerimientos/{id:long}/decidir", async (HttpContext ctx, long id, DecisionRequerimientoRequest peticion, ComprasService compras) =>
            Results.Ok(await compras.DecidirRequerimientoAsync(id, peticion, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Aprobacion");

        // Devoluciones de ventas
        app.MapGet("/api/devoluciones", async (VentasService ventas, long? pedidoId) =>
            Results.Ok(await ventas.ListarDevolucionesAsync(pedidoId))).RequireAuthorization();
        app.MapPost("/api/pedidos-venta/{id:long}/devolver", async (HttpContext ctx, long id, DevolucionRequest peticion, VentasService ventas) =>
            Results.Ok(await ventas.DevolverPedidoAsync(id, peticion, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Despacho");

        // Lotes, vencimientos y flota ampliada
        app.MapGet("/api/stock/lotes", async (OperacionesExtraService ops, bool? porVencer, string? q) =>
            Results.Ok(await ops.ListarLotesAsync(porVencer, q))).RequireAuthorization();
        app.MapPost("/api/stock/lotes", async (HttpContext ctx, LoteRequest peticion, OperacionesExtraService ops) =>
            Results.Ok(await ops.CrearLoteAsync(peticion, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Almacen");
        app.MapGet("/api/flota/eventos", async (OperacionesExtraService ops, long? vehiculoId) =>
            Results.Ok(await ops.ListarEventosFlotaAsync(vehiculoId))).RequireAuthorization();
        app.MapPost("/api/flota/eventos", async (HttpContext ctx, FlotaEventoRequest peticion, OperacionesExtraService ops) =>
            Results.Ok(await ops.CrearEventoFlotaAsync(peticion, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Operaciones");

        // RRHH: novedades y planilla base
        app.MapGet("/api/rrhh/novedades", async (RrhhService rrhh, long? empleadoId) =>
            Results.Ok(await rrhh.ListarNovedadesAsync(empleadoId))).RequireAuthorization();
        app.MapPost("/api/rrhh/novedades", async (HttpContext ctx, NovedadRrhhRequest peticion, RrhhService rrhh) =>
            Results.Ok(await rrhh.CrearNovedadAsync(peticion, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Rrhh");
        app.MapGet("/api/rrhh/planilla", async (RrhhService rrhh, string? periodo) =>
            Results.Ok(await rrhh.PlanillaAsync(periodo ?? DateTime.UtcNow.ToString("yyyy-MM")))).RequireAuthorization("Rrhh");

        // Cierres mensuales
        app.MapGet("/api/cierres", async (ReportesService reportes) => Results.Ok(await reportes.ListarCierresAsync())).RequireAuthorization();
        app.MapPost("/api/cierres/{periodo}", async (HttpContext ctx, string periodo, ReportesService reportes) =>
            Results.Ok(await reportes.CerrarMesAsync(periodo, ActorId(ctx), Actor(ctx)))).RequireAuthorization("Aprobacion");

        // Dashboard, reportes y exportación CSV
        app.MapGet("/api/dashboard", async (ReportesService reportes) => Results.Ok(await reportes.DashboardAsync())).RequireAuthorization();
        app.MapGet("/api/reportes", async (ReportesService reportes) => Results.Ok(await reportes.ReportesAsync())).RequireAuthorization();
        app.MapGet("/api/reportes/export", async (ReportesService reportes, string? tipo, string? formato) =>
        {
            var tipoFinal = tipo ?? "inventario";
            var formatoFinal = (formato ?? "csv").Trim().ToLowerInvariant();
            var bytes = await reportes.ExportarReporteAsync(tipoFinal, formatoFinal);
            var (contentType, extension) = formatoFinal switch
            {
                "excel" => ("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "xlsx"),
                "pdf" => ("application/pdf", "pdf"),
                _ => ("text/csv; charset=utf-8", "csv"),
            };
            return Results.File(bytes, contentType, $"{tipoFinal}.{extension}");
        }).RequireAuthorization();
        app.MapGet("/api/comprobantes/{id:long}/pdf", async (ReportesService reportes, long id) =>
        {
            var bytes = await reportes.PdfComprobanteAsync(id);
            return Results.File(bytes, "application/pdf", $"comprobante-{id}.pdf");
        }).RequireAuthorization();
    }
}
