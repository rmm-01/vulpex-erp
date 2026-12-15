using System.Globalization;
using VulpexErp.Api.Data;
using VulpexErp.Api.Models;
using VulpexErp.Api.Security;

namespace VulpexErp.Api.Services;

public sealed class ManufacturaService
{
    private readonly ErpDatabase _db;
    private readonly AuditoriaService _auditoria;

    public ManufacturaService(ErpDatabase db, AuditoriaService auditoria)
    {
        _db = db;
        _auditoria = auditoria;
    }

    private const string SelectOrden = """
        SELECT o.id, o.numero, o.producto_id AS productoId, p.codigo AS productoCodigo, p.nombre AS producto,
               o.cantidad_planificada AS cantidadPlanificada, o.cantidad_producida AS cantidadProducida,
               o.merma, o.estado, o.fecha_inicio AS fechaInicio, o.fecha_fin AS fechaFin,
               o.responsable, o.observacion,
               CASE WHEN o.cantidad_planificada > 0 THEN ROUND(100.0 * o.cantidad_producida / o.cantidad_planificada, 1) ELSE 0 END AS eficiencia
        FROM ordenes_produccion o JOIN productos p ON p.id = o.producto_id
        """;

    public async Task<List<Dictionary<string, object?>>> ListarOrdenesAsync(string? estado) =>
        await _db.QueryAsync($"{SelectOrden} WHERE (@estado IS NULL OR o.estado = @estado) ORDER BY o.id DESC LIMIT 200",
            ("@estado", string.IsNullOrWhiteSpace(estado) ? null : estado));

    public async Task<Dictionary<string, object?>> CrearOrdenAsync(OrdenProduccionRequest p, long actorId, string actor)
    {
        if (p.CantidadPlanificada is null or <= 0) throw ErpException.Invalido("cantidad-invalida", "La cantidad planificada debe ser mayor a cero.");
        var producto = await _db.QueryOneAsync("SELECT id, nombre FROM productos WHERE id = @id", ("@id", p.ProductoId))
            ?? throw ErpException.NoEncontrado("Producto no encontrado.");
        await using var conexion = _db.Abrir();
        using var tx = _db.IniciarTransaccion(conexion);
        var secuencia = await _db.SiguienteSecuenciaAsync(conexion, tx, "ordenes_produccion");
        var numero = $"OP-{secuencia:0000}";
        var id = await _db.ScalarLongAsync(conexion, tx, """
            INSERT INTO ordenes_produccion (numero, producto_id, cantidad_planificada, estado, fecha_inicio, responsable, observacion, usuario_id)
            VALUES (@n, @p, @c, 'planificada', @f, @r, @o, @u) RETURNING id
            """, ("@n", numero), ("@p", p.ProductoId), ("@c", p.CantidadPlanificada!.Value), ("@f", DateTime.UtcNow.ToString("yyyy-MM-dd")),
            ("@r", p.Responsable), ("@o", p.Observacion), ("@u", actorId));
        await _auditoria.RegistrarEnTransaccionAsync(conexion, tx, actorId, actor, "CREAR", "ordenes_produccion", id.ToString(), $"{numero} · {producto["nombre"]}");
        tx.Commit();
        return (await _db.QueryOneAsync($"{SelectOrden} WHERE o.id = @id", ("@id", id)))!;
    }

    public async Task<Dictionary<string, object?>> IniciarOrdenAsync(long id, long actorId, string actor)
    {
        await using var conexion = _db.Abrir();
        using var tx = _db.IniciarTransaccion(conexion);
        var orden = await _db.QueryOneAsync(conexion, tx, "SELECT id, numero, estado FROM ordenes_produccion WHERE id = @id", ("@id", id))
            ?? throw ErpException.NoEncontrado("Orden de producción no encontrada.");
        if (Convert.ToString(orden["estado"]) != "planificada") throw ErpException.Conflicto("estado-invalido", "Solo se puede iniciar una orden planificada.");
        await _db.ExecAsync(conexion, tx, "UPDATE ordenes_produccion SET estado = 'en_proceso' WHERE id = @id", ("@id", id));
        await _auditoria.RegistrarEnTransaccionAsync(conexion, tx, actorId, actor, "INICIAR", "ordenes_produccion", id.ToString(), Convert.ToString(orden["numero"]) ?? string.Empty);
        tx.Commit();
        return (await _db.QueryOneAsync($"{SelectOrden} WHERE o.id = @id", ("@id", id)))!;
    }

    public async Task<Dictionary<string, object?>> TerminarOrdenAsync(long id, TerminarOrdenRequest p, long actorId, string actor)
    {
        if (p.CantidadProducida is null or < 0 || p.Merma is null or < 0) throw ErpException.Invalido("datos-invalidos", "Cantidad producida y merma deben ser no negativas.");
        await using var conexion = _db.Abrir();
        using var tx = _db.IniciarTransaccion(conexion);
        var orden = await _db.QueryOneAsync(conexion, tx, "SELECT id, numero, estado, cantidad_planificada AS planificada FROM ordenes_produccion WHERE id = @id", ("@id", id))
            ?? throw ErpException.NoEncontrado("Orden de producción no encontrada.");
        if (Convert.ToString(orden["estado"]) != "en_proceso") throw ErpException.Conflicto("estado-invalido", "Solo se puede terminar una orden en proceso.");
        var planificada = Convert.ToDecimal(orden["planificada"], CultureInfo.InvariantCulture);
        if (p.CantidadProducida + p.Merma > planificada * 1.5m)
            throw ErpException.Invalido("cantidades-invalidas", "La producción y merma superan ampliamente lo planificado; revisa los valores.");
        await _db.ExecAsync(conexion, tx, """
            UPDATE ordenes_produccion SET estado = 'terminada', cantidad_producida = @c, merma = @m, fecha_fin = @f,
                   observacion = COALESCE(@o, observacion) WHERE id = @id
            """, ("@c", p.CantidadProducida!.Value), ("@m", p.Merma!.Value), ("@f", DateTime.UtcNow.ToString("yyyy-MM-dd")), ("@o", p.Observacion), ("@id", id));
        await _auditoria.RegistrarEnTransaccionAsync(conexion, tx, actorId, actor, "TERMINAR", "ordenes_produccion", id.ToString(), $"{orden["numero"]}: {p.CantidadProducida} producidas, {p.Merma} merma");
        tx.Commit();
        return (await _db.QueryOneAsync($"{SelectOrden} WHERE o.id = @id", ("@id", id)))!;
    }

    public async Task<List<Dictionary<string, object?>>> ListarInspeccionesAsync() =>
        await _db.QueryAsync("""
            SELECT i.id, i.orden_id AS ordenId, o.numero AS ordenNumero, i.producto_id AS productoId,
                   p.codigo AS productoCodigo, p.nombre AS producto, i.fecha, i.muestra, i.resultado,
                   i.defectos, i.observacion, i.responsable, u.usuario
            FROM inspecciones_calidad i
            JOIN productos p ON p.id = i.producto_id
            LEFT JOIN ordenes_produccion o ON o.id = i.orden_id
            LEFT JOIN usuarios u ON u.id = i.usuario_id
            ORDER BY i.id DESC LIMIT 200
            """);

    public async Task<Dictionary<string, object?>> CrearInspeccionAsync(InspeccionCalidadRequest p, long actorId, string actor)
    {
        var resultado = (p.Resultado ?? "aprobado").Trim().ToLowerInvariant();
        if (resultado is not ("aprobado" or "rechazado" or "observado")) throw ErpException.Invalido("resultado-invalido", "Resultado de calidad inválido.");
        _ = await _db.QueryOneAsync("SELECT id FROM productos WHERE id = @id", ("@id", p.ProductoId)) ?? throw ErpException.NoEncontrado("Producto no encontrado.");
        if (p.OrdenId is not null)
        {
            _ = await _db.QueryOneAsync("SELECT id FROM ordenes_produccion WHERE id = @id", ("@id", p.OrdenId)) ?? throw ErpException.NoEncontrado("Orden de producción no encontrada.");
        }
        var id = await _db.InsertarYObtenerIdAsync("""
            INSERT INTO inspecciones_calidad (orden_id, producto_id, fecha, muestra, resultado, defectos, observacion, responsable, usuario_id)
            VALUES (@o, @p, @f, @m, @r, @d, @ob, @res, @u) RETURNING id
            """, ("@o", p.OrdenId), ("@p", p.ProductoId), ("@f", DateTime.UtcNow.ToString("yyyy-MM-dd")), ("@m", p.Muestra),
            ("@r", resultado), ("@d", p.Defectos), ("@ob", p.Observacion), ("@res", p.Responsable), ("@u", actorId));
        await _auditoria.RegistrarAsync(actorId, actor, "INSPECCION", "calidad", id.ToString(), $"{resultado} · {p.Muestra ?? "sin muestra"}");
        return (await _db.QueryOneAsync("""
            SELECT i.id, i.orden_id AS ordenId, o.numero AS ordenNumero, i.producto_id AS productoId, p.nombre AS producto,
                   i.fecha, i.muestra, i.resultado, i.defectos, i.observacion, i.responsable
            FROM inspecciones_calidad i JOIN productos p ON p.id = i.producto_id LEFT JOIN ordenes_produccion o ON o.id = i.orden_id WHERE i.id = @id
            """, ("@id", id)))!;
    }
}
