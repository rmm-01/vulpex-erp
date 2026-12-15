using VulpexErp.Api.Data;
using VulpexErp.Api.Models;
using VulpexErp.Api.Security;

namespace VulpexErp.Api.Services;

public sealed class AuthService
{
    private static readonly HashSet<string> RolesValidos = new(StringComparer.OrdinalIgnoreCase)
    {
        "ADMINISTRADOR", "VENTAS", "ALMACEN", "LOGISTICA", "GERENCIA", "RRHH", "OPERACIONES",
    };

    private readonly ErpDatabase _db;
    private readonly JwtTokens _tokens;
    private readonly AuditoriaService _auditoria;
    private readonly LoginRateLimiter _limitador;

    public AuthService(ErpDatabase db, JwtTokens tokens, AuditoriaService auditoria, LoginRateLimiter limitador)
    {
        _db = db;
        _tokens = tokens;
        _auditoria = auditoria;
        _limitador = limitador;
    }

    public async Task<Dictionary<string, object?>> LoginAsync(string? usuario, string? password, string? ip = null)
    {
        if (string.IsNullOrWhiteSpace(usuario) || string.IsNullOrWhiteSpace(password))
        {
            throw ErpException.Invalido("credenciales-requeridas", "Usuario y contraseña son obligatorios.");
        }
        var claveLimite = $"{usuario.Trim().ToLowerInvariant()}|{ip ?? "local"}";
        if (_limitador.EstaBloqueado(claveLimite, out var espera))
        {
            throw new ErpException(StatusCodes.Status429TooManyRequests, "demasiados-intentos",
                $"Demasiados intentos fallidos. Reintenta en {(int)Math.Ceiling(espera.TotalSeconds)} segundos.");
        }
        var fila = await _db.QueryOneAsync(
            "SELECT id, usuario, nombre, rol, password_hash AS passwordHash, activo, token_version AS tokenVersion FROM usuarios WHERE usuario = @u",
            ("@u", usuario.Trim()));
        if (fila is null || Convert.ToInt64(fila["activo"]) != 1 || !PasswordHasher.Verificar(password, Convert.ToString(fila["passwordHash"])!))
        {
            _limitador.RegistrarFallo(claveLimite);
            throw ErpException.NoAutorizado("credenciales-invalidas", "Usuario o contraseña incorrectos.");
        }
        _limitador.Limpiar(claveLimite);
        var sesion = new UsuarioSesion(
            Convert.ToInt64(fila["id"]),
            Convert.ToString(fila["usuario"])!,
            Convert.ToString(fila["nombre"])!,
            Convert.ToString(fila["rol"])!,
            Convert.ToInt32(fila["tokenVersion"]));
        await _auditoria.RegistrarAsync(sesion.Id, sesion.Usuario, "LOGIN", "auth", sesion.Id.ToString(), "Inicio de sesión");
        return new Dictionary<string, object?>
        {
            ["token"] = _tokens.Crear(sesion),
            ["usuario"] = new { id = sesion.Id, usuario = sesion.Usuario, nombre = sesion.Nombre, rol = sesion.Rol },
        };
    }

    public async Task<List<Dictionary<string, object?>>> ListarUsuariosAsync()
    {
        return await _db.QueryAsync("""
            SELECT id, usuario, nombre, rol, activo, creado_en AS creadoEn
            FROM usuarios ORDER BY id
            """);
    }

    public async Task<Dictionary<string, object?>> CrearUsuarioAsync(UsuarioRequest peticion, long actorId, string actor)
    {
        var usuario = peticion.Usuario?.Trim().ToLowerInvariant();
        var nombre = peticion.Nombre?.Trim();
        var rol = peticion.Rol?.Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(usuario) || string.IsNullOrWhiteSpace(nombre) || string.IsNullOrWhiteSpace(peticion.Password) || peticion.Password.Length < 8)
        {
            throw ErpException.Invalido("datos-invalidos", "Usuario, nombre y contraseña (mínimo 8 caracteres) son obligatorios.");
        }
        if (rol is null || !RolesValidos.Contains(rol))
        {
            throw ErpException.Invalido("rol-invalido", "Rol no válido.");
        }
        var existente = await _db.QueryOneAsync("SELECT id FROM usuarios WHERE usuario = @u", ("@u", usuario));
        if (existente is not null) throw ErpException.Conflicto("usuario-existente", "El usuario ya existe.");

        var id = await _db.InsertarYObtenerIdAsync("""
            INSERT INTO usuarios (usuario, nombre, rol, password_hash, activo, creado_en)
            VALUES (@u, @n, @r, @p, 1, @f) RETURNING id
            """, ("@u", usuario), ("@n", nombre), ("@r", rol), ("@p", PasswordHasher.Hash(peticion.Password!)), ("@f", DateTime.UtcNow.ToString("s")));
        await _auditoria.RegistrarAsync(actorId, actor, "CREAR", "usuarios", id.ToString(), $"Usuario {usuario} ({rol})");
        return (await _db.QueryOneAsync("SELECT id, usuario, nombre, rol, activo, creado_en AS creadoEn FROM usuarios WHERE id = @id", ("@id", id)))!;
    }

    public async Task<Dictionary<string, object?>> ActualizarUsuarioAsync(long id, UsuarioRequest peticion, long actorId, string actor)
    {
        var actual = await _db.QueryOneAsync("SELECT id, usuario, nombre, rol, activo FROM usuarios WHERE id = @id", ("@id", id))
            ?? throw ErpException.NoEncontrado("Usuario no encontrado.");
        var nombre = peticion.Nombre?.Trim() ?? Convert.ToString(actual["nombre"])!;
        var rol = (peticion.Rol?.Trim().ToUpperInvariant()) ?? Convert.ToString(actual["rol"])!;
        if (!RolesValidos.Contains(rol)) throw ErpException.Invalido("rol-invalido", "Rol no válido.");
        var activo = peticion.Activo ?? Convert.ToInt64(actual["activo"]) == 1;
        if (id == 1 && (!activo || rol != "ADMINISTRADOR"))
        {
            throw ErpException.Conflicto("proteger-admin", "No se puede desactivar ni cambiar el rol del administrador principal.");
        }
        await _db.ExecAsync("UPDATE usuarios SET nombre = @n, rol = @r, activo = @a WHERE id = @id", ("@n", nombre), ("@r", rol), ("@a", activo ? 1 : 0), ("@id", id));
        var revocarToken = !activo || rol != Convert.ToString(actual["rol"]);
        if (!string.IsNullOrWhiteSpace(peticion.Password))
        {
            if (peticion.Password.Length < 8) throw ErpException.Invalido("password-corta", "La contraseña debe tener al menos 8 caracteres.");
            await _db.ExecAsync("UPDATE usuarios SET password_hash = @p WHERE id = @id", ("@p", PasswordHasher.Hash(peticion.Password)), ("@id", id));
            revocarToken = true;
        }
        if (revocarToken)
        {
            await _db.ExecAsync("UPDATE usuarios SET token_version = token_version + 1 WHERE id = @id", ("@id", id));
        }
        await _auditoria.RegistrarAsync(actorId, actor, "ACTUALIZAR", "usuarios", id.ToString(), $"Usuario {actual["usuario"]}");
        return (await _db.QueryOneAsync("SELECT id, usuario, nombre, rol, activo, creado_en AS creadoEn FROM usuarios WHERE id = @id", ("@id", id)))!;
    }

    public async Task<List<Dictionary<string, object?>>> ListarParametrosAsync() =>
        await _db.QueryAsync("SELECT clave, valor, descripcion FROM parametros ORDER BY clave");

    public async Task<Dictionary<string, object?>> ActualizarParametroAsync(string clave, string? valor, long actorId, string actor)
    {
        if (valor is null) throw ErpException.Invalido("valor-requerido", "El valor es obligatorio.");
        var filas = await _db.ExecAsync("UPDATE parametros SET valor = @v WHERE clave = @c", ("@v", valor), ("@c", clave));
        if (filas == 0) throw ErpException.NoEncontrado("Parámetro no encontrado.");
        await _auditoria.RegistrarAsync(actorId, actor, "ACTUALIZAR", "parametros", clave, $"Parámetro {clave} = {valor}");
        return (await _db.QueryOneAsync("SELECT clave, valor, descripcion FROM parametros WHERE clave = @c", ("@c", clave)))!;
    }
}
