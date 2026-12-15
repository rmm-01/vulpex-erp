using VulpexErp.Api.Data;
using VulpexErp.Api.Models;
using VulpexErp.Api.Security;

namespace VulpexErp.Api.Services;

public sealed class CatalogosService
{
    private readonly ErpDatabase _db;
    private readonly AuditoriaService _auditoria;

    public CatalogosService(ErpDatabase db, AuditoriaService auditoria)
    {
        _db = db;
        _auditoria = auditoria;
    }

    private static string Like(string? q) => $"%{(q ?? string.Empty).Trim()}%";

    public async Task<List<Dictionary<string, object?>>> ListarClientesAsync(string? q, int limite = 200, int desplazamiento = 0)
    {
        return await _db.QueryAsync("""
            SELECT id, documento, nombre, contacto, telefono, email, direccion, activo
            FROM clientes
            WHERE @q = '%%' OR documento LIKE @q OR nombre LIKE @q
            ORDER BY nombre LIMIT @lim OFFSET @off
            """, ("@q", Like(q)), ("@lim", Math.Clamp(limite, 1, 500)), ("@off", Math.Max(0, desplazamiento)));
    }

    public async Task<Dictionary<string, object?>> CrearClienteAsync(ClienteRequest p, long actorId, string actor)
    {
        if (string.IsNullOrWhiteSpace(p.Documento) || string.IsNullOrWhiteSpace(p.Nombre))
            throw ErpException.Invalido("datos-invalidos", "Documento y nombre son obligatorios.");
        if (await _db.QueryOneAsync("SELECT id FROM clientes WHERE documento = @d", ("@d", p.Documento.Trim())) is not null)
            throw ErpException.Conflicto("documento-existente", "Ya existe un cliente con ese documento.");
        var id = await _db.InsertarYObtenerIdAsync("""
            INSERT INTO clientes (documento, nombre, contacto, telefono, email, direccion, activo)
            VALUES (@d, @n, @c, @t, @e, @dir, 1) RETURNING id
            """, ("@d", p.Documento.Trim()), ("@n", p.Nombre.Trim()), ("@c", p.Contacto), ("@t", p.Telefono), ("@e", p.Email), ("@dir", p.Direccion));
        await _auditoria.RegistrarAsync(actorId, actor, "CREAR", "clientes", id.ToString(), p.Nombre.Trim());
        return (await _db.QueryOneAsync("SELECT id, documento, nombre, contacto, telefono, email, direccion, activo FROM clientes WHERE id = @id", ("@id", id)))!;
    }

    public async Task<Dictionary<string, object?>> ActualizarClienteAsync(long id, ClienteRequest p, long actorId, string actor)
    {
        var actual = await _db.QueryOneAsync("SELECT * FROM clientes WHERE id = @id", ("@id", id)) ?? throw ErpException.NoEncontrado("Cliente no encontrado.");
        if (string.IsNullOrWhiteSpace(p.Documento) || string.IsNullOrWhiteSpace(p.Nombre))
            throw ErpException.Invalido("datos-invalidos", "Documento y nombre son obligatorios.");
        var duplicado = await _db.QueryOneAsync("SELECT id FROM clientes WHERE documento = @d AND id <> @id", ("@d", p.Documento.Trim()), ("@id", id));
        if (duplicado is not null) throw ErpException.Conflicto("documento-existente", "Ya existe otro cliente con ese documento.");
        await _db.ExecAsync("UPDATE clientes SET documento = @d, nombre = @n, contacto = @c, telefono = @t, email = @e, direccion = @dir WHERE id = @id",
            ("@d", p.Documento.Trim()), ("@n", p.Nombre.Trim()), ("@c", p.Contacto), ("@t", p.Telefono), ("@e", p.Email), ("@dir", p.Direccion), ("@id", id));
        await _auditoria.RegistrarAsync(actorId, actor, "ACTUALIZAR", "clientes", id.ToString(), p.Nombre.Trim());
        return (await _db.QueryOneAsync("SELECT id, documento, nombre, contacto, telefono, email, direccion, activo FROM clientes WHERE id = @id", ("@id", id)))!;
    }

    public async Task<List<Dictionary<string, object?>>> ListarProveedoresAsync(string? q, int limite = 200, int desplazamiento = 0)
    {
        return await _db.QueryAsync("""
            SELECT id, ruc, nombre, contacto, telefono, email, activo
            FROM proveedores
            WHERE @q = '%%' OR ruc LIKE @q OR nombre LIKE @q
            ORDER BY nombre LIMIT @lim OFFSET @off
            """, ("@q", Like(q)), ("@lim", Math.Clamp(limite, 1, 500)), ("@off", Math.Max(0, desplazamiento)));
    }

    public async Task<Dictionary<string, object?>> CrearProveedorAsync(ProveedorRequest p, long actorId, string actor)
    {
        if (string.IsNullOrWhiteSpace(p.Ruc) || string.IsNullOrWhiteSpace(p.Nombre))
            throw ErpException.Invalido("datos-invalidos", "RUC y nombre son obligatorios.");
        if (await _db.QueryOneAsync("SELECT id FROM proveedores WHERE ruc = @r", ("@r", p.Ruc.Trim())) is not null)
            throw ErpException.Conflicto("ruc-existente", "Ya existe un proveedor con ese RUC.");
        var id = await _db.InsertarYObtenerIdAsync("""
            INSERT INTO proveedores (ruc, nombre, contacto, telefono, email, activo)
            VALUES (@r, @n, @c, @t, @e, 1) RETURNING id
            """, ("@r", p.Ruc.Trim()), ("@n", p.Nombre.Trim()), ("@c", p.Contacto), ("@t", p.Telefono), ("@e", p.Email));
        await _auditoria.RegistrarAsync(actorId, actor, "CREAR", "proveedores", id.ToString(), p.Nombre.Trim());
        return (await _db.QueryOneAsync("SELECT id, ruc, nombre, contacto, telefono, email, activo FROM proveedores WHERE id = @id", ("@id", id)))!;
    }

    public async Task<Dictionary<string, object?>> ActualizarProveedorAsync(long id, ProveedorRequest p, long actorId, string actor)
    {
        var actual = await _db.QueryOneAsync("SELECT * FROM proveedores WHERE id = @id", ("@id", id)) ?? throw ErpException.NoEncontrado("Proveedor no encontrado.");
        if (string.IsNullOrWhiteSpace(p.Ruc) || string.IsNullOrWhiteSpace(p.Nombre))
            throw ErpException.Invalido("datos-invalidos", "RUC y nombre son obligatorios.");
        if (await _db.QueryOneAsync("SELECT id FROM proveedores WHERE ruc = @r AND id <> @id", ("@r", p.Ruc.Trim()), ("@id", id)) is not null)
            throw ErpException.Conflicto("ruc-existente", "Ya existe otro proveedor con ese RUC.");
        await _db.ExecAsync("UPDATE proveedores SET ruc = @r, nombre = @n, contacto = @c, telefono = @t, email = @e WHERE id = @id",
            ("@r", p.Ruc.Trim()), ("@n", p.Nombre.Trim()), ("@c", p.Contacto), ("@t", p.Telefono), ("@e", p.Email), ("@id", id));
        await _auditoria.RegistrarAsync(actorId, actor, "ACTUALIZAR", "proveedores", id.ToString(), p.Nombre.Trim());
        return (await _db.QueryOneAsync("SELECT id, ruc, nombre, contacto, telefono, email, activo FROM proveedores WHERE id = @id", ("@id", id)))!;
    }

    public async Task<List<Dictionary<string, object?>>> ListarProductosAsync(string? q, int limite = 200, int desplazamiento = 0)
    {
        return await _db.QueryAsync("""
            SELECT p.id, p.codigo, p.nombre, p.categoria, p.unidad, p.precio, p.costo,
                   p.stock_minimo AS stockMinimo, p.activo,
                   COALESCE((SELECT SUM(s.cantidad) FROM stock s WHERE s.producto_id = p.id), 0) AS stockTotal
            FROM productos p
            WHERE @q = '%%' OR p.codigo LIKE @q OR p.nombre LIKE @q OR p.categoria LIKE @q
            ORDER BY p.nombre LIMIT @lim OFFSET @off
            """, ("@q", Like(q)), ("@lim", Math.Clamp(limite, 1, 500)), ("@off", Math.Max(0, desplazamiento)));
    }

    public async Task<Dictionary<string, object?>> CrearProductoAsync(ProductoRequest p, long actorId, string actor)
    {
        ValidarProducto(p);
        if (await _db.QueryOneAsync("SELECT id FROM productos WHERE codigo = @c", ("@c", p.Codigo!.Trim())) is not null)
            throw ErpException.Conflicto("codigo-existente", "Ya existe un producto con ese código.");
        var id = await _db.InsertarYObtenerIdAsync("""
            INSERT INTO productos (codigo, nombre, categoria, unidad, precio, costo, stock_minimo, activo)
            VALUES (@c, @n, @cat, @u, @p, @co, @m, 1) RETURNING id
            """, ("@c", p.Codigo!.Trim()), ("@n", p.Nombre!.Trim()), ("@cat", p.Categoria!.Trim()), ("@u", p.Unidad!.Trim()),
            ("@p", Math.Round(p.Precio!.Value, 2, MidpointRounding.AwayFromZero)),
            ("@co", Math.Round(p.Costo!.Value, 2, MidpointRounding.AwayFromZero)),
            ("@m", p.StockMinimo!.Value));
        await _auditoria.RegistrarAsync(actorId, actor, "CREAR", "productos", id.ToString(), p.Nombre!.Trim());
        return (await _db.QueryOneAsync("SELECT id, codigo, nombre, categoria, unidad, precio, costo, stock_minimo AS stockMinimo, activo FROM productos WHERE id = @id", ("@id", id)))!;
    }

    public async Task<Dictionary<string, object?>> ActualizarProductoAsync(long id, ProductoRequest p, long actorId, string actor)
    {
        _ = await _db.QueryOneAsync("SELECT id FROM productos WHERE id = @id", ("@id", id)) ?? throw ErpException.NoEncontrado("Producto no encontrado.");
        ValidarProducto(p);
        if (await _db.QueryOneAsync("SELECT id FROM productos WHERE codigo = @c AND id <> @id", ("@c", p.Codigo!.Trim()), ("@id", id)) is not null)
            throw ErpException.Conflicto("codigo-existente", "Ya existe otro producto con ese código.");
        await _db.ExecAsync("""
            UPDATE productos SET codigo = @c, nombre = @n, categoria = @cat, unidad = @u,
                   precio = @p, costo = @co, stock_minimo = @m
            WHERE id = @id
            """, ("@c", p.Codigo!.Trim()), ("@n", p.Nombre!.Trim()), ("@cat", p.Categoria!.Trim()), ("@u", p.Unidad!.Trim()),
            ("@p", Math.Round(p.Precio!.Value, 2, MidpointRounding.AwayFromZero)),
            ("@co", Math.Round(p.Costo!.Value, 2, MidpointRounding.AwayFromZero)),
            ("@m", p.StockMinimo!.Value), ("@id", id));
        await _auditoria.RegistrarAsync(actorId, actor, "ACTUALIZAR", "productos", id.ToString(), p.Nombre!.Trim());
        return (await _db.QueryOneAsync("SELECT id, codigo, nombre, categoria, unidad, precio, costo, stock_minimo AS stockMinimo, activo FROM productos WHERE id = @id", ("@id", id)))!;
    }

    private static void ValidarProducto(ProductoRequest p)
    {
        if (string.IsNullOrWhiteSpace(p.Codigo) || string.IsNullOrWhiteSpace(p.Nombre) || string.IsNullOrWhiteSpace(p.Categoria) || string.IsNullOrWhiteSpace(p.Unidad))
            throw ErpException.Invalido("datos-invalidos", "Código, nombre, categoría y unidad son obligatorios.");
        if (p.Precio is null or < 0 || p.Costo is null or < 0 || p.StockMinimo is null or < 0)
            throw ErpException.Invalido("datos-invalidos", "Precio, costo y stock mínimo deben ser mayores o iguales a cero.");
    }

    public async Task<List<Dictionary<string, object?>>> ListarAlmacenesAsync() =>
        await _db.QueryAsync("SELECT id, nombre, ubicacion FROM almacenes ORDER BY id");

    public async Task<Dictionary<string, object?>> CrearAlmacenAsync(AlmacenRequest p, long actorId, string actor)
    {
        if (string.IsNullOrWhiteSpace(p.Nombre)) throw ErpException.Invalido("datos-invalidos", "El nombre del almacén es obligatorio.");
        if (await _db.QueryOneAsync("SELECT id FROM almacenes WHERE nombre = @n", ("@n", p.Nombre.Trim())) is not null)
            throw ErpException.Conflicto("almacen-existente", "Ya existe un almacén con ese nombre.");
        var id = await _db.InsertarYObtenerIdAsync("INSERT INTO almacenes (nombre, ubicacion) VALUES (@n, @u) RETURNING id", ("@n", p.Nombre.Trim()), ("@u", p.Ubicacion));
        await _auditoria.RegistrarAsync(actorId, actor, "CREAR", "almacenes", id.ToString(), p.Nombre.Trim());
        return (await _db.QueryOneAsync("SELECT id, nombre, ubicacion FROM almacenes WHERE id = @id", ("@id", id)))!;
    }
}
