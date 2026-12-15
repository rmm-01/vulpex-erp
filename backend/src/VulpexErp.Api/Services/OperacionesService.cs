using System.Globalization;
using VulpexErp.Api.Data;
using VulpexErp.Api.Models;
using VulpexErp.Api.Security;

namespace VulpexErp.Api.Services;

public sealed class OperacionesService
{
    private readonly ErpDatabase _db;
    private readonly AuditoriaService _auditoria;

    public OperacionesService(ErpDatabase db, AuditoriaService auditoria)
    {
        _db = db;
        _auditoria = auditoria;
    }

    public async Task<List<Dictionary<string, object?>>> ListarVehiculosAsync() =>
        await _db.QueryAsync("""
            SELECT id, placa, tipo, marca, modelo, anio, estado, horometro, responsable,
                   proximo_mantenimiento AS proximoMantenimiento, documento_vence AS documentoVence,
                   CASE WHEN documento_vence IS NOT NULL AND date(documento_vence) <= date('now', '+30 days') THEN 1 ELSE 0 END AS documentoPorVencer
            FROM vehiculos ORDER BY placa
            """);

    public async Task<Dictionary<string, object?>> CrearVehiculoAsync(VehiculoRequest p, long actorId, string actor)
    {
        if (string.IsNullOrWhiteSpace(p.Placa) || string.IsNullOrWhiteSpace(p.Tipo))
            throw ErpException.Invalido("datos-invalidos", "Placa y tipo son obligatorios.");
        if (await _db.QueryOneAsync("SELECT id FROM vehiculos WHERE placa = @p", ("@p", p.Placa.Trim().ToUpperInvariant())) is not null)
            throw ErpException.Conflicto("placa-existente", "Ya existe un vehículo con esa placa.");
        var id = await _db.InsertarYObtenerIdAsync("""
            INSERT INTO vehiculos (placa, tipo, marca, modelo, anio, estado, horometro, responsable, proximo_mantenimiento, documento_vence)
            VALUES (@pl, @t, @m, @mo, @a, 'operativo', @h, @r, @pm, @dv) RETURNING id
            """, ("@pl", p.Placa.Trim().ToUpperInvariant()), ("@t", p.Tipo.Trim()), ("@m", p.Marca), ("@mo", p.Modelo), ("@a", p.Anio),
            ("@h", p.Horometro ?? 0), ("@r", p.Responsable), ("@pm", p.ProximoMantenimiento), ("@dv", p.DocumentoVence));
        await _auditoria.RegistrarAsync(actorId, actor, "CREAR", "vehiculos", id.ToString(), p.Placa.Trim().ToUpperInvariant());
        return (await _db.QueryOneAsync("SELECT id, placa, tipo, marca, modelo, anio, estado, horometro, responsable, proximo_mantenimiento AS proximoMantenimiento, documento_vence AS documentoVence FROM vehiculos WHERE id = @id", ("@id", id)))!;
    }

    public async Task<Dictionary<string, object?>> ActualizarVehiculoAsync(long id, VehiculoRequest p, long actorId, string actor)
    {
        var actual = await _db.QueryOneAsync("SELECT * FROM vehiculos WHERE id = @id", ("@id", id)) ?? throw ErpException.NoEncontrado("Vehículo no encontrado.");
        if (string.IsNullOrWhiteSpace(p.Placa) || string.IsNullOrWhiteSpace(p.Tipo))
            throw ErpException.Invalido("datos-invalidos", "Placa y tipo son obligatorios.");
        if (await _db.QueryOneAsync("SELECT id FROM vehiculos WHERE placa = @p AND id <> @id", ("@p", p.Placa.Trim().ToUpperInvariant()), ("@id", id)) is not null)
            throw ErpException.Conflicto("placa-existente", "Ya existe otro vehículo con esa placa.");
        await _db.ExecAsync("""
            UPDATE vehiculos SET placa = @pl, tipo = @t, marca = @m, modelo = @mo, anio = @a, estado = @est,
                   horometro = @h, responsable = @r, proximo_mantenimiento = @pm, documento_vence = @dv WHERE id = @id
            """, ("@pl", p.Placa.Trim().ToUpperInvariant()), ("@t", p.Tipo.Trim()), ("@m", p.Marca), ("@mo", p.Modelo), ("@a", p.Anio),
            ("@est", string.IsNullOrWhiteSpace(p.Estado) ? Convert.ToString(actual["estado"]) : p.Estado), ("@h", p.Horometro ?? Convert.ToDecimal(actual["horometro"], CultureInfo.InvariantCulture)),
            ("@r", p.Responsable), ("@pm", p.ProximoMantenimiento), ("@dv", p.DocumentoVence), ("@id", id));
        await _auditoria.RegistrarAsync(actorId, actor, "ACTUALIZAR", "vehiculos", id.ToString(), p.Placa.Trim().ToUpperInvariant());
        return (await _db.QueryOneAsync("SELECT id, placa, tipo, marca, modelo, anio, estado, horometro, responsable, proximo_mantenimiento AS proximoMantenimiento, documento_vence AS documentoVence FROM vehiculos WHERE id = @id", ("@id", id)))!;
    }

    public async Task<List<Dictionary<string, object?>>> ListarMantenimientosAsync(long? vehiculoId) =>
        await _db.QueryAsync("""
            SELECT m.id, m.vehiculo_id AS vehiculoId, v.placa, v.tipo AS tipoVehiculo, m.tipo, m.descripcion,
                   m.fecha_inicio AS fechaInicio, m.fecha_fin AS fechaFin, m.costo, m.estado, u.usuario AS creadoPor
            FROM mantenimientos m
            JOIN vehiculos v ON v.id = m.vehiculo_id
            LEFT JOIN usuarios u ON u.id = m.usuario_id
            WHERE (@vehiculoId IS NULL OR m.vehiculo_id = @vehiculoId)
            ORDER BY m.estado = 'abierto' DESC, m.id DESC
            """, ("@vehiculoId", vehiculoId));

    public async Task<Dictionary<string, object?>> CrearMantenimientoAsync(MantenimientoRequest p, long actorId, string actor)
    {
        var tipo = (p.Tipo ?? "preventivo").Trim().ToLowerInvariant();
        if (tipo is not ("preventivo" or "correctivo")) throw ErpException.Invalido("tipo-invalido", "Tipo de mantenimiento inválido.");
        if (string.IsNullOrWhiteSpace(p.Descripcion)) throw ErpException.Invalido("descripcion-requerida", "La descripción es obligatoria.");
        var vehiculo = await _db.QueryOneAsync("SELECT id, placa, estado FROM vehiculos WHERE id = @id", ("@id", p.VehiculoId))
            ?? throw ErpException.NoEncontrado("Vehículo no encontrado.");
        var abierto = await _db.QueryOneAsync("SELECT id FROM mantenimientos WHERE vehiculo_id = @v AND estado = 'abierto'", ("@v", p.VehiculoId));
        if (abierto is not null) throw ErpException.Conflicto("mantenimiento-abierto", "El vehículo ya tiene un mantenimiento abierto.");
        await using var conexion = _db.Abrir();
        using var tx = _db.IniciarTransaccion(conexion);
        var id = await _db.ScalarLongAsync(conexion, tx, """
            INSERT INTO mantenimientos (vehiculo_id, tipo, descripcion, fecha_inicio, costo, estado, usuario_id)
            VALUES (@v, @t, @d, @f, @c, 'abierto', @u) RETURNING id
            """, ("@v", p.VehiculoId), ("@t", tipo), ("@d", p.Descripcion.Trim()), ("@f", DateTime.UtcNow.ToString("yyyy-MM-dd")),
            ("@c", Math.Round(p.Costo ?? 0, 2, MidpointRounding.AwayFromZero)), ("@u", actorId));
        await _db.ExecAsync(conexion, tx, "UPDATE vehiculos SET estado = 'en_taller' WHERE id = @v", ("@v", p.VehiculoId));
        tx.Commit();
        await _auditoria.RegistrarAsync(actorId, actor, "CREAR", "mantenimientos", id.ToString(), $"Mantenimiento de {vehiculo["placa"]}");
        return (await _db.QueryOneAsync("""
            SELECT m.id, m.vehiculo_id AS vehiculoId, v.placa, m.tipo, m.descripcion, m.fecha_inicio AS fechaInicio,
                   m.fecha_fin AS fechaFin, m.costo, m.estado
            FROM mantenimientos m JOIN vehiculos v ON v.id = m.vehiculo_id WHERE m.id = @id
            """, ("@id", id)))!;
    }

    public async Task<Dictionary<string, object?>> CerrarMantenimientoAsync(long id, decimal? costo, long actorId, string actor)
    {
        var mantenimiento = await _db.QueryOneAsync("SELECT id, vehiculo_id AS vehiculoId, estado, costo FROM mantenimientos WHERE id = @id", ("@id", id))
            ?? throw ErpException.NoEncontrado("Mantenimiento no encontrado.");
        if (Convert.ToString(mantenimiento["estado"]) != "abierto") throw ErpException.Conflicto("estado-invalido", "El mantenimiento ya está cerrado.");
        var costoFinal = Math.Round(costo ?? Convert.ToDecimal(mantenimiento["costo"], CultureInfo.InvariantCulture), 2, MidpointRounding.AwayFromZero);
        await using var conexion = _db.Abrir();
        using var tx = _db.IniciarTransaccion(conexion);
        await _db.ExecAsync(conexion, tx, "UPDATE mantenimientos SET estado = 'cerrado', fecha_fin = @f, costo = @c WHERE id = @id",
            ("@f", DateTime.UtcNow.ToString("yyyy-MM-dd")), ("@c", costoFinal), ("@id", id));
        await _db.ExecAsync(conexion, tx, "UPDATE vehiculos SET estado = 'operativo', proximo_mantenimiento = @p WHERE id = @v",
            ("@p", DateTime.UtcNow.AddDays(30).ToString("yyyy-MM-dd")), ("@v", mantenimiento["vehiculoId"]));
        tx.Commit();
        await _auditoria.RegistrarAsync(actorId, actor, "CERRAR", "mantenimientos", id.ToString(), $"Cierre con costo {costoFinal}");
        return (await _db.QueryOneAsync("SELECT m.id, m.vehiculo_id AS vehiculoId, v.placa, m.tipo, m.descripcion, m.fecha_inicio AS fechaInicio, m.fecha_fin AS fechaFin, m.costo, m.estado FROM mantenimientos m JOIN vehiculos v ON v.id = m.vehiculo_id WHERE m.id = @id", ("@id", id)))!;
    }

    public async Task<List<Dictionary<string, object?>>> ListarPartesAsync(string? desde, string? hasta, string? area) =>
        await _db.QueryAsync("""
            SELECT p.id, p.fecha, p.turno, p.area, p.toneladas, p.ley, p.responsable, p.observacion, u.usuario AS creadoPor
            FROM partes_produccion p LEFT JOIN usuarios u ON u.id = p.usuario_id
            WHERE (@desde IS NULL OR p.fecha >= @desde)
              AND (@hasta IS NULL OR p.fecha <= @hasta)
              AND (@area IS NULL OR p.area = @area)
            ORDER BY p.fecha DESC, p.id DESC
            """, ("@desde", string.IsNullOrWhiteSpace(desde) ? null : desde), ("@hasta", string.IsNullOrWhiteSpace(hasta) ? null : hasta), ("@area", string.IsNullOrWhiteSpace(area) ? null : area));

    public async Task<Dictionary<string, object?>> CrearParteAsync(ParteProduccionRequest p, long actorId, string actor)
    {
        if (string.IsNullOrWhiteSpace(p.Turno) || string.IsNullOrWhiteSpace(p.Area) || p.Toneladas is null or <= 0 || p.Ley is null or < 0)
            throw ErpException.Invalido("datos-invalidos", "Turno, área, toneladas (> 0) y ley son obligatorios.");
        var id = await _db.InsertarYObtenerIdAsync("""
            INSERT INTO partes_produccion (fecha, turno, area, toneladas, ley, responsable, observacion, usuario_id)
            VALUES (@f, @t, @a, @ton, @ley, @r, @o, @u) RETURNING id
            """, ("@f", string.IsNullOrWhiteSpace(p.Fecha) ? DateTime.UtcNow.ToString("yyyy-MM-dd") : p.Fecha), ("@t", p.Turno.Trim()),
            ("@a", p.Area.Trim()), ("@ton", p.Toneladas!.Value), ("@ley", p.Ley!.Value), ("@r", p.Responsable), ("@o", p.Observacion), ("@u", actorId));
        await _auditoria.RegistrarAsync(actorId, actor, "CREAR", "partes_produccion", id.ToString(), $"{p.Area} {p.Toneladas} t");
        return (await _db.QueryOneAsync("SELECT id, fecha, turno, area, toneladas, ley, responsable, observacion FROM partes_produccion WHERE id = @id", ("@id", id)))!;
    }

    public async Task<List<Dictionary<string, object?>>> ListarMuestrasAsync() =>
        await _db.QueryAsync("""
            SELECT m.id, m.codigo, m.proyecto, m.tipo, m.fecha, m.estado, m.responsable,
                   (SELECT COUNT(*) FROM analisis_laboratorio a WHERE a.muestra_id = m.id) AS cantidadAnalisis
            FROM muestras m ORDER BY m.id DESC
            """);

    public async Task<Dictionary<string, object?>> ObtenerMuestraAsync(long id)
    {
        var muestra = await _db.QueryOneAsync("SELECT id, codigo, proyecto, tipo, fecha, estado, responsable FROM muestras WHERE id = @id", ("@id", id))
            ?? throw ErpException.NoEncontrado("Muestra no encontrada.");
        muestra["analisis"] = await _db.QueryAsync("SELECT id, elemento, ley, unidad, fecha FROM analisis_laboratorio WHERE muestra_id = @id ORDER BY id", ("@id", id));
        return muestra;
    }

    public async Task<Dictionary<string, object?>> CrearMuestraAsync(MuestraRequest p, long actorId, string actor)
    {
        if (string.IsNullOrWhiteSpace(p.Proyecto) || string.IsNullOrWhiteSpace(p.Tipo))
            throw ErpException.Invalido("datos-invalidos", "Proyecto y tipo son obligatorios.");
        await using var conexion = _db.Abrir();
        using var tx = _db.IniciarTransaccion(conexion);
        var secuencia = await _db.SiguienteSecuenciaAsync(conexion, tx, "muestras");
        var codigo = $"MUE-{secuencia:0000}";
        var id = await _db.ScalarLongAsync(conexion, tx, """
            INSERT INTO muestras (codigo, proyecto, tipo, fecha, estado, responsable)
            VALUES (@c, @p, @t, @f, 'registrada', @r) RETURNING id
            """, ("@c", codigo), ("@p", p.Proyecto.Trim()), ("@t", p.Tipo.Trim()), ("@f", DateTime.UtcNow.ToString("yyyy-MM-dd")), ("@r", p.Responsable));
        tx.Commit();
        await _auditoria.RegistrarAsync(actorId, actor, "CREAR", "muestras", id.ToString(), codigo);
        return await ObtenerMuestraAsync(id);
    }

    public async Task<Dictionary<string, object?>> AgregarAnalisisAsync(long muestraId, AnalisisRequest p, long actorId, string actor)
    {
        if (string.IsNullOrWhiteSpace(p.Elemento) || p.Ley is null or < 0 || string.IsNullOrWhiteSpace(p.Unidad))
            throw ErpException.Invalido("datos-invalidos", "Elemento, ley (>= 0) y unidad son obligatorios.");
        var muestra = await _db.QueryOneAsync("SELECT id, codigo, estado FROM muestras WHERE id = @id", ("@id", muestraId))
            ?? throw ErpException.NoEncontrado("Muestra no encontrada.");
        await using var conexion = _db.Abrir();
        using var tx = _db.IniciarTransaccion(conexion);
        await _db.ExecAsync(conexion, tx, "INSERT INTO analisis_laboratorio (muestra_id, elemento, ley, unidad, fecha) VALUES (@m, @e, @l, @u, @f)",
            ("@m", muestraId), ("@e", p.Elemento.Trim()), ("@l", p.Ley!.Value), ("@u", p.Unidad.Trim()), ("@f", DateTime.UtcNow.ToString("yyyy-MM-dd")));
        if (Convert.ToString(muestra["estado"]) == "registrada")
        {
            await _db.ExecAsync(conexion, tx, "UPDATE muestras SET estado = 'en_analisis' WHERE id = @id", ("@id", muestraId));
        }
        tx.Commit();
        await _auditoria.RegistrarAsync(actorId, actor, "ANALISIS", "muestras", muestraId.ToString(), $"{p.Elemento} {p.Ley} {p.Unidad}");
        return await ObtenerMuestraAsync(muestraId);
    }

    public async Task<List<Dictionary<string, object?>>> ListarTareasAsync(string? estado) =>
        await _db.QueryAsync("""
            SELECT t.id, t.titulo, t.descripcion, t.responsable_id AS responsableId, u.nombre AS responsable,
                   t.prioridad, t.estado, t.fecha_limite AS fechaLimite, t.creado_en AS creadoEn
            FROM tareas t LEFT JOIN usuarios u ON u.id = t.responsable_id
            WHERE (@estado IS NULL OR t.estado = @estado)
            ORDER BY CASE t.estado WHEN 'pendiente' THEN 0 WHEN 'en_progreso' THEN 1 ELSE 2 END,
                     CASE t.prioridad WHEN 'alta' THEN 0 WHEN 'media' THEN 1 ELSE 2 END, t.id DESC
            """, ("@estado", string.IsNullOrWhiteSpace(estado) ? null : estado));

    public async Task<Dictionary<string, object?>> CrearTareaAsync(TareaRequest p, long actorId, string actor)
    {
        if (string.IsNullOrWhiteSpace(p.Titulo)) throw ErpException.Invalido("titulo-requerido", "El título es obligatorio.");
        var prioridad = (p.Prioridad ?? "media").Trim().ToLowerInvariant();
        if (prioridad is not ("alta" or "media" or "baja")) prioridad = "media";
        var id = await _db.InsertarYObtenerIdAsync("""
            INSERT INTO tareas (titulo, descripcion, responsable_id, prioridad, estado, fecha_limite, creado_en)
            VALUES (@t, @d, @r, @p, 'pendiente', @fl, @f) RETURNING id
            """, ("@t", p.Titulo.Trim()), ("@d", p.Descripcion), ("@r", p.ResponsableId), ("@p", prioridad), ("@fl", p.FechaLimite), ("@f", DateTime.UtcNow.ToString("s")));
        await _auditoria.RegistrarAsync(actorId, actor, "CREAR", "tareas", id.ToString(), p.Titulo.Trim());
        return (await _db.QueryOneAsync("SELECT t.id, t.titulo, t.descripcion, t.responsable_id AS responsableId, u.nombre AS responsable, t.prioridad, t.estado, t.fecha_limite AS fechaLimite, t.creado_en AS creadoEn FROM tareas t LEFT JOIN usuarios u ON u.id = t.responsable_id WHERE t.id = @id", ("@id", id)))!;
    }

    public async Task<Dictionary<string, object?>> ActualizarTareaAsync(long id, TareaRequest p, long actorId, string actor)
    {
        var actual = await _db.QueryOneAsync("SELECT * FROM tareas WHERE id = @id", ("@id", id)) ?? throw ErpException.NoEncontrado("Tarea no encontrada.");
        var titulo = string.IsNullOrWhiteSpace(p.Titulo) ? Convert.ToString(actual["titulo"])! : p.Titulo.Trim();
        var estado = string.IsNullOrWhiteSpace(p.Estado) ? Convert.ToString(actual["estado"])! : p.Estado.Trim().ToLowerInvariant();
        if (estado is not ("pendiente" or "en_progreso" or "completada")) estado = Convert.ToString(actual["estado"])!;
        var prioridad = string.IsNullOrWhiteSpace(p.Prioridad) ? Convert.ToString(actual["prioridad"])! : p.Prioridad.Trim().ToLowerInvariant();
        await _db.ExecAsync("""
            UPDATE tareas SET titulo = @t, descripcion = @d, responsable_id = @r, prioridad = @p, estado = @e, fecha_limite = @fl
            WHERE id = @id
            """, ("@t", titulo), ("@d", p.Descripcion ?? Convert.ToString(actual["descripcion"])), ("@r", p.ResponsableId ?? (object?)actual["responsable_id"]),
            ("@p", prioridad), ("@e", estado), ("@fl", p.FechaLimite ?? (object?)actual["fecha_limite"]), ("@id", id));
        await _auditoria.RegistrarAsync(actorId, actor, "ACTUALIZAR", "tareas", id.ToString(), titulo);
        return (await _db.QueryOneAsync("SELECT t.id, t.titulo, t.descripcion, t.responsable_id AS responsableId, u.nombre AS responsable, t.prioridad, t.estado, t.fecha_limite AS fechaLimite, t.creado_en AS creadoEn FROM tareas t LEFT JOIN usuarios u ON u.id = t.responsable_id WHERE t.id = @id", ("@id", id)))!;
    }
}
