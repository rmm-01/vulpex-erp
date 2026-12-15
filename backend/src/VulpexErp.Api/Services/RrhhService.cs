using VulpexErp.Api.Data;
using VulpexErp.Api.Models;
using VulpexErp.Api.Security;

namespace VulpexErp.Api.Services;

public sealed class RrhhService
{
    private readonly ErpDatabase _db;
    private readonly AuditoriaService _auditoria;

    public RrhhService(ErpDatabase db, AuditoriaService auditoria)
    {
        _db = db;
        _auditoria = auditoria;
    }

    public async Task<List<Dictionary<string, object?>>> ListarEmpleadosAsync(string? q) =>
        await _db.QueryAsync("""
            SELECT id, documento, nombre, cargo, area, fecha_ingreso AS fechaIngreso, activo, sueldo
            FROM empleados
            WHERE @q = '%%' OR documento LIKE @q OR nombre LIKE @q OR area LIKE @q
            ORDER BY nombre
            """, ("@q", $"%{(q ?? string.Empty).Trim()}%"));

    public async Task<Dictionary<string, object?>> CrearEmpleadoAsync(EmpleadoRequest p, long actorId, string actor)
    {
        if (string.IsNullOrWhiteSpace(p.Documento) || string.IsNullOrWhiteSpace(p.Nombre) || string.IsNullOrWhiteSpace(p.Cargo) || string.IsNullOrWhiteSpace(p.Area))
            throw ErpException.Invalido("datos-invalidos", "Documento, nombre, cargo y área son obligatorios.");
        if (await _db.QueryOneAsync("SELECT id FROM empleados WHERE documento = @d", ("@d", p.Documento.Trim())) is not null)
            throw ErpException.Conflicto("documento-existente", "Ya existe un empleado con ese documento.");
        var id = await _db.InsertarYObtenerIdAsync("""
            INSERT INTO empleados (documento, nombre, cargo, area, fecha_ingreso, activo, sueldo)
            VALUES (@d, @n, @c, @a, @f, 1, @s) RETURNING id
            """, ("@d", p.Documento.Trim()), ("@n", p.Nombre.Trim()), ("@c", p.Cargo.Trim()), ("@a", p.Area.Trim()),
            ("@f", string.IsNullOrWhiteSpace(p.FechaIngreso) ? DateTime.UtcNow.ToString("yyyy-MM-dd") : p.FechaIngreso!),
            ("@s", Math.Round(p.Sueldo ?? 0, 2, MidpointRounding.AwayFromZero)));
        await _auditoria.RegistrarAsync(actorId, actor, "CREAR", "empleados", id.ToString(), p.Nombre.Trim());
        return (await _db.QueryOneAsync("SELECT id, documento, nombre, cargo, area, fecha_ingreso AS fechaIngreso, activo, sueldo FROM empleados WHERE id = @id", ("@id", id)))!;
    }

    public async Task<Dictionary<string, object?>> ActualizarEmpleadoAsync(long id, EmpleadoRequest p, long actorId, string actor)
    {
        var actual = await _db.QueryOneAsync("SELECT * FROM empleados WHERE id = @id", ("@id", id)) ?? throw ErpException.NoEncontrado("Empleado no encontrado.");
        if (string.IsNullOrWhiteSpace(p.Documento) || string.IsNullOrWhiteSpace(p.Nombre) || string.IsNullOrWhiteSpace(p.Cargo) || string.IsNullOrWhiteSpace(p.Area))
            throw ErpException.Invalido("datos-invalidos", "Documento, nombre, cargo y área son obligatorios.");
        if (await _db.QueryOneAsync("SELECT id FROM empleados WHERE documento = @d AND id <> @id", ("@d", p.Documento.Trim()), ("@id", id)) is not null)
            throw ErpException.Conflicto("documento-existente", "Ya existe otro empleado con ese documento.");
        var activo = p.Activo ?? Convert.ToInt64(actual["activo"]) == 1;
        await _db.ExecAsync("""
            UPDATE empleados SET documento = @d, nombre = @n, cargo = @c, area = @a, fecha_ingreso = @f, activo = @ac, sueldo = @s
            WHERE id = @id
            """, ("@d", p.Documento.Trim()), ("@n", p.Nombre.Trim()), ("@c", p.Cargo.Trim()), ("@a", p.Area.Trim()),
            ("@f", string.IsNullOrWhiteSpace(p.FechaIngreso) ? Convert.ToString(actual["fecha_ingreso"]) : p.FechaIngreso!), ("@ac", activo ? 1 : 0),
            ("@s", Math.Round(p.Sueldo ?? Convert.ToDecimal(actual["sueldo"], System.Globalization.CultureInfo.InvariantCulture), 2, MidpointRounding.AwayFromZero)), ("@id", id));
        await _auditoria.RegistrarAsync(actorId, actor, "ACTUALIZAR", "empleados", id.ToString(), p.Nombre.Trim());
        return (await _db.QueryOneAsync("SELECT id, documento, nombre, cargo, area, fecha_ingreso AS fechaIngreso, activo, sueldo FROM empleados WHERE id = @id", ("@id", id)))!;
    }

    public async Task<List<Dictionary<string, object?>>> ListarAsistenciasAsync(string? fecha) =>
        await _db.QueryAsync("""
            SELECT a.id, a.empleado_id AS empleadoId, e.nombre AS empleado, e.area, a.fecha, a.estado, a.horas, a.observacion
            FROM asistencias a JOIN empleados e ON e.id = a.empleado_id
            WHERE (@fecha IS NULL OR a.fecha = @fecha)
            ORDER BY a.fecha DESC, e.nombre
            LIMIT 300
            """, ("@fecha", string.IsNullOrWhiteSpace(fecha) ? null : fecha));

    public async Task<Dictionary<string, object?>> RegistrarAsistenciaAsync(AsistenciaRequest p, long actorId, string actor)
    {
        var estado = (p.Estado ?? "presente").Trim().ToLowerInvariant();
        if (estado is not ("presente" or "falta" or "vacaciones" or "permiso"))
            throw ErpException.Invalido("estado-invalido", "Estado de asistencia inválido.");
        if (p.Horas is < 0) throw ErpException.Invalido("horas-invalidas", "Las horas no pueden ser negativas.");
        _ = await _db.QueryOneAsync("SELECT id FROM empleados WHERE id = @id", ("@id", p.EmpleadoId)) ?? throw ErpException.NoEncontrado("Empleado no encontrado.");
        var fecha = string.IsNullOrWhiteSpace(p.Fecha) ? DateTime.UtcNow.ToString("yyyy-MM-dd") : p.Fecha!;
        await _db.ExecAsync("""
            INSERT INTO asistencias (empleado_id, fecha, estado, horas, observacion)
            VALUES (@e, @f, @es, @h, @o)
            ON CONFLICT(empleado_id, fecha) DO UPDATE SET estado = excluded.estado, horas = excluded.horas, observacion = excluded.observacion
            """, ("@e", p.EmpleadoId), ("@f", fecha), ("@es", estado), ("@h", p.Horas ?? (estado == "presente" ? 8 : 0)), ("@o", p.Observacion));
        await _auditoria.RegistrarAsync(actorId, actor, "ASISTENCIA", "asistencias", p.EmpleadoId.ToString(), $"{fecha} {estado}");
        return (await _db.QueryOneAsync("""
            SELECT a.id, a.empleado_id AS empleadoId, e.nombre AS empleado, e.area, a.fecha, a.estado, a.horas, a.observacion
            FROM asistencias a JOIN empleados e ON e.id = a.empleado_id
            WHERE a.empleado_id = @e AND a.fecha = @f
            """, ("@e", p.EmpleadoId), ("@f", fecha)))!;
    }

    public async Task<List<Dictionary<string, object?>>> ListarNovedadesAsync(long? empleadoId)
    {
        return await _db.QueryAsync("""
            SELECT n.id, n.empleado_id AS empleadoId, e.nombre AS empleado, e.area, n.tipo, n.fecha,
                   n.horas, n.monto, n.detalle, u.usuario
            FROM novedades_rrhh n JOIN empleados e ON e.id = n.empleado_id LEFT JOIN usuarios u ON u.id = n.usuario_id
            WHERE (@empleadoId IS NULL OR n.empleado_id = @empleadoId)
            ORDER BY n.fecha DESC, n.id DESC LIMIT 200
            """, ("@empleadoId", empleadoId));
    }

    public async Task<Dictionary<string, object?>> CrearNovedadAsync(NovedadRrhhRequest p, long actorId, string actor)
    {
        var tipo = p.Tipo?.Trim().ToLowerInvariant();
        if (tipo is not ("hora_extra" or "vacacion" or "adelanto" or "contrato" or "examen_medico"))
            throw ErpException.Invalido("tipo-invalido", "Tipo de novedad inválido.");
        _ = await _db.QueryOneAsync("SELECT id FROM empleados WHERE id = @id", ("@id", p.EmpleadoId))
            ?? throw ErpException.NoEncontrado("Empleado no encontrado.");
        var monto = Math.Round(p.Monto ?? 0, 2, MidpointRounding.AwayFromZero);
        if (monto < 0) throw ErpException.Invalido("monto-invalido", "El monto no puede ser negativo.");
        var id = await _db.InsertarYObtenerIdAsync("""
            INSERT INTO novedades_rrhh (empleado_id, tipo, fecha, horas, monto, detalle, usuario_id)
            VALUES (@e, @t, @f, @h, @m, @d, @u) RETURNING id
            """, ("@e", p.EmpleadoId), ("@t", tipo), ("@f", string.IsNullOrWhiteSpace(p.Fecha) ? DateTime.UtcNow.ToString("yyyy-MM-dd") : p.Fecha),
            ("@h", p.Horas), ("@m", monto), ("@d", p.Detalle), ("@u", actorId));
        await _auditoria.RegistrarAsync(actorId, actor, "NOVEDAD", "rrhh", id.ToString(), $"{tipo} {monto:0.00}");
        return (await _db.QueryOneAsync("""
            SELECT n.id, n.empleado_id AS empleadoId, e.nombre AS empleado, n.tipo, n.fecha, n.horas, n.monto, n.detalle
            FROM novedades_rrhh n JOIN empleados e ON e.id = n.empleado_id WHERE n.id = @id
            """, ("@id", id)))!;
    }

    public async Task<Dictionary<string, object?>> PlanillaAsync(string periodo)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(periodo, @"^\d{4}-\d{2}$"))
            throw ErpException.Invalido("periodo-invalido", "El periodo debe tener formato YYYY-MM.");
        var filas = await _db.QueryAsync("""
            SELECT e.id AS empleadoId, e.nombre AS empleado, e.area, ROUND(e.sueldo, 2) AS sueldo,
                   COALESCE((SELECT ROUND(SUM(n.monto), 2) FROM novedades_rrhh n WHERE n.empleado_id = e.id AND n.tipo = 'hora_extra' AND substr(n.fecha, 1, 7) = @p), 0) AS extras,
                   COALESCE((SELECT ROUND(SUM(n.monto), 2) FROM novedades_rrhh n WHERE n.empleado_id = e.id AND n.tipo = 'adelanto' AND substr(n.fecha, 1, 7) = @p), 0) AS adelantos
            FROM empleados e WHERE e.activo = 1 ORDER BY e.nombre
            """, ("@p", periodo));
        foreach (var fila in filas)
        {
            var sueldo = Convert.ToDecimal(fila["sueldo"], System.Globalization.CultureInfo.InvariantCulture);
            var extras = Convert.ToDecimal(fila["extras"], System.Globalization.CultureInfo.InvariantCulture);
            var adelantos = Convert.ToDecimal(fila["adelantos"], System.Globalization.CultureInfo.InvariantCulture);
            fila["neto"] = Math.Round(sueldo + extras - adelantos, 2, MidpointRounding.AwayFromZero);
        }
        return new Dictionary<string, object?>
        {
            ["periodo"] = periodo,
            ["empleados"] = filas,
            ["totalNeto"] = filas.Sum(f => Convert.ToDecimal(f["neto"], System.Globalization.CultureInfo.InvariantCulture)),
        };
    }
}
