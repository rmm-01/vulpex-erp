using System.Data;
using System.Globalization;
using Microsoft.Data.Sqlite;
using VulpexErp.Api.Security;

namespace VulpexErp.Api.Data;

public sealed class ErpDatabase
{
    private readonly string _ruta;
    private readonly object _bloqueo = new();

    public ErpDatabase(string ruta)
    {
        _ruta = Path.GetFullPath(ruta);
        Inicializar();
    }

    public string Ruta => _ruta;

    public void Reiniciar()
    {
        lock (_bloqueo)
        {
            SqliteConnection.ClearAllPools();
            foreach (var sufijo in new[] { "", "-wal", "-shm" })
            {
                var archivo = _ruta + sufijo;
                if (File.Exists(archivo)) File.Delete(archivo);
            }
            Inicializar();
        }
    }

    public SqliteConnection Abrir()
    {
        var conexion = new SqliteConnection($"Data Source={_ruta};Cache=Shared;Foreign Keys=True;Default Timeout=5");
        conexion.Open();
        using var pragma = conexion.CreateCommand();
        pragma.CommandText = "PRAGMA busy_timeout = 5000";
        pragma.ExecuteNonQuery();
        return conexion;
    }

    public async Task<List<Dictionary<string, object?>>> QueryAsync(string sql, params (string Nombre, object? Valor)[] parametros)
    {
        await using var conexion = Abrir();
        return await QueryAsync(conexion, null, sql, parametros);
    }

    public async Task<List<Dictionary<string, object?>>> QueryAsync(SqliteConnection conexion, SqliteTransaction? transaccion, string sql, params (string Nombre, object? Valor)[] parametros)
    {
        await using var comando = conexion.CreateCommand();
        comando.Transaction = transaccion;
        comando.CommandText = sql;
        foreach (var (nombre, valor) in parametros) comando.Parameters.AddWithValue(nombre, valor ?? DBNull.Value);
        await using var lector = await comando.ExecuteReaderAsync();
        var lista = new List<Dictionary<string, object?>>();
        while (await lector.ReadAsync())
        {
            var fila = new Dictionary<string, object?>(StringComparer.Ordinal);
            for (var i = 0; i < lector.FieldCount; i++)
            {
                fila[lector.GetName(i)] = lector.IsDBNull(i) ? null : lector.GetValue(i);
            }
            lista.Add(fila);
        }
        return lista;
    }

    public async Task<Dictionary<string, object?>?> QueryOneAsync(string sql, params (string Nombre, object? Valor)[] parametros)
    {
        var filas = await QueryAsync(sql, parametros);
        return filas.FirstOrDefault();
    }

    public async Task<Dictionary<string, object?>?> QueryOneAsync(SqliteConnection conexion, SqliteTransaction? transaccion, string sql, params (string Nombre, object? Valor)[] parametros)
    {
        var filas = await QueryAsync(conexion, transaccion, sql, parametros);
        return filas.FirstOrDefault();
    }

    public async Task<int> ExecAsync(string sql, params (string Nombre, object? Valor)[] parametros)
    {
        await using var conexion = Abrir();
        return await ExecAsync(conexion, null, sql, parametros);
    }

    public async Task<long> InsertarYObtenerIdAsync(string sqlConReturning, params (string Nombre, object? Valor)[] parametros)
    {
        await using var conexion = Abrir();
        return await ScalarLongAsync(conexion, null, sqlConReturning, parametros);
    }

    public SqliteTransaction IniciarTransaccion(SqliteConnection conexion) =>
        conexion.BeginTransaction(IsolationLevel.Serializable, deferred: false);

    public async Task<long> SiguienteSecuenciaAsync(SqliteConnection conexion, SqliteTransaction tx, string nombre)
    {
        var fila = await QueryOneAsync(conexion, tx,
            "UPDATE secuencias SET valor = valor + 1 WHERE nombre = @n RETURNING valor", ("@n", nombre));
        if (fila is not null) return Convert.ToInt64(fila["valor"], CultureInfo.InvariantCulture);
        await ExecAsync(conexion, tx, "INSERT INTO secuencias (nombre, valor) VALUES (@n, 1)", ("@n", nombre));
        return 1;
    }

    public async Task<string?> UltimaMigracionAsync()
    {
        var fila = await QueryOneAsync("SELECT id FROM migraciones ORDER BY id DESC LIMIT 1");
        return fila is null ? null : Convert.ToString(fila["id"]);
    }

    public async Task<int> ExecAsync(SqliteConnection conexion, SqliteTransaction? transaccion, string sql, params (string Nombre, object? Valor)[] parametros)
    {
        await using var comando = conexion.CreateCommand();
        comando.Transaction = transaccion;
        comando.CommandText = sql;
        foreach (var (nombre, valor) in parametros) comando.Parameters.AddWithValue(nombre, valor ?? DBNull.Value);
        return await comando.ExecuteNonQueryAsync();
    }

    public async Task<long> ScalarLongAsync(SqliteConnection conexion, SqliteTransaction? transaccion, string sql, params (string Nombre, object? Valor)[] parametros)
    {
        await using var comando = conexion.CreateCommand();
        comando.Transaction = transaccion;
        comando.CommandText = sql;
        foreach (var (nombre, valor) in parametros) comando.Parameters.AddWithValue(nombre, valor ?? DBNull.Value);
        var resultado = await comando.ExecuteScalarAsync();
        return resultado is null or DBNull ? 0 : Convert.ToInt64(resultado, CultureInfo.InvariantCulture);
    }

    private void Inicializar()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_ruta)!);
        using var conexion = new SqliteConnection($"Data Source={_ruta};Cache=Shared;Foreign Keys=True");
        conexion.Open();
        using (var wal = conexion.CreateCommand())
        {
            wal.CommandText = "PRAGMA journal_mode = WAL";
            wal.ExecuteNonQuery();
        }
        Ejecutar(conexion, null, Esquema);
        AsegurarColumna(conexion, "usuarios", "token_version", "INTEGER NOT NULL DEFAULT 1");
        if (AsegurarColumna(conexion, "stock", "costo_promedio", "REAL NOT NULL DEFAULT 0"))
        {
            Ejecutar(conexion, null, """
                UPDATE stock SET costo_promedio = COALESCE((SELECT p.costo FROM productos p WHERE p.id = stock.producto_id), 0)
                """);
        }
        using (var migracion = conexion.CreateCommand())
        {
            migracion.CommandText = """
                CREATE TABLE IF NOT EXISTS migraciones (
                    id TEXT PRIMARY KEY,
                    aplicada_en TEXT NOT NULL
                );
                """;
            migracion.ExecuteNonQuery();
        }
        RegistrarMigracion(conexion, "001_esquema_base");
        using (var conteo = conexion.CreateCommand())
        {
            conteo.CommandText = "SELECT COUNT(*) FROM usuarios";
            var existe = Convert.ToInt64(conteo.ExecuteScalar(), CultureInfo.InvariantCulture) > 0;
            if (!existe) Sembrar(conexion);
        }
        AsegurarSecuencias(conexion);
        RegistrarMigracion(conexion, "002_robustez_concurrencia_idempotencia");
        RegistrarMigracion(conexion, "003_costo_promedio_stock");
    }

    private static void RegistrarMigracion(SqliteConnection conexion, string id)
    {
        using var comando = conexion.CreateCommand();
        comando.CommandText = "INSERT OR IGNORE INTO migraciones (id, aplicada_en) VALUES (@id, @f)";
        comando.Parameters.AddWithValue("@id", id);
        comando.Parameters.AddWithValue("@f", DateTime.UtcNow.ToString("s"));
        comando.ExecuteNonQuery();
    }

    private static bool AsegurarColumna(SqliteConnection conexion, string tabla, string columna, string definicion)
    {
        var existe = false;
        using (var info = conexion.CreateCommand())
        {
            info.CommandText = $"PRAGMA table_info({tabla})";
            using var lector = info.ExecuteReader();
            while (lector.Read())
            {
                if (string.Equals(lector.GetString(1), columna, StringComparison.OrdinalIgnoreCase)) existe = true;
            }
        }
        if (existe) return false;
        using var alter = conexion.CreateCommand();
        alter.CommandText = $"ALTER TABLE {tabla} ADD COLUMN {columna} {definicion}";
        alter.ExecuteNonQuery();
        return true;
    }

    private static void AsegurarSecuencias(SqliteConnection conexion)
    {
        using var comando = conexion.CreateCommand();
        comando.CommandText = """
            INSERT OR IGNORE INTO secuencias (nombre, valor)
            SELECT 'pedidos_venta', COALESCE(MAX(id), 0) FROM pedidos_venta;
            INSERT OR IGNORE INTO secuencias (nombre, valor)
            SELECT 'ordenes_compra', COALESCE(MAX(id), 0) FROM ordenes_compra;
            INSERT OR IGNORE INTO secuencias (nombre, valor)
            SELECT 'muestras', COALESCE(MAX(id), 0) FROM muestras;
            INSERT OR IGNORE INTO secuencias (nombre, valor)
            SELECT 'requerimientos', COALESCE(MAX(id), 0) FROM requerimientos;
            INSERT OR IGNORE INTO secuencias (nombre, valor)
            SELECT 'ordenes_produccion', COALESCE(MAX(id), 0) FROM ordenes_produccion;
            """;
        comando.ExecuteNonQuery();
    }

    private static void Ejecutar(SqliteConnection conexion, SqliteTransaction? transaccion, string sql, params (string Nombre, object? Valor)[] parametros)
    {
        using var comando = conexion.CreateCommand();
        comando.Transaction = transaccion;
        comando.CommandText = sql;
        foreach (var (nombre, valor) in parametros) comando.Parameters.AddWithValue(nombre, valor ?? DBNull.Value);
        comando.ExecuteNonQuery();
    }

    private static void Sembrar(SqliteConnection conexion)
    {
        using var tx = conexion.BeginTransaction();
        var ahora = DateTime.UtcNow;
        var hoy = ahora.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        string Fecha(int dias) => ahora.AddDays(dias).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        string Mes(int mesesAtras, int dia = 10)
        {
            var baseMes = new DateTime(ahora.Year, ahora.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(-mesesAtras);
            return baseMes.AddDays(Math.Min(dia - 1, 27)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        // Usuarios demo con contraseña hasheada PBKDF2.
        var usuarios = new (string Usuario, string Nombre, string Rol, string Password)[]
        {
            ("admin", "Administrador del Sistema", "ADMINISTRADOR", "admin123"),
            ("ventas", "Sofía Herrera", "VENTAS", "ventas123"),
            ("almacen", "Carlos Medina", "ALMACEN", "almacen123"),
            ("logistica", "Lucía Paredes", "LOGISTICA", "logistica123"),
            ("gerencia", "Ricardo Salazar", "GERENCIA", "gerencia123"),
            ("rrhh", "Elena Campos", "RRHH", "rrhh123"),
            ("operaciones", "Diego Vargas", "OPERACIONES", "operaciones123"),
        };
        foreach (var u in usuarios)
        {
            Ejecutar(conexion, tx, "INSERT INTO usuarios (usuario, nombre, rol, password_hash, activo, creado_en) VALUES (@u, @n, @r, @p, 1, @f)",
                ("@u", u.Usuario), ("@n", u.Nombre), ("@r", u.Rol), ("@p", PasswordHasher.Hash(u.Password)), ("@f", ahora.ToString("s")));
        }

        Ejecutar(conexion, tx, """
            INSERT INTO clientes (id, documento, nombre, contacto, telefono, email, direccion, activo) VALUES
              (1, '20100000001', 'Minera Andina S.A.', 'Rosa Vega', '999111001', 'compras@andina.demo', 'Av. Los Andes 120', 1),
              (2, '20100000002', 'Constructora Litoral S.A.C.', 'Marco Ruiz', '999111002', 'proyectos@litoral.demo', 'Calle Puerto 45', 1),
              (3, '20100000003', 'Agroindustrial Sur E.I.R.L.', 'Lucía Paz', '999111003', 'logistica@agrosur.demo', 'Carretera Sur km 8', 1),
              (4, '20100000004', 'Servicios Industriales Delta S.A.', 'Iván Soto', '999111004', 'operaciones@delta.demo', 'Jr. Talleres 310', 1);
            INSERT INTO proveedores (id, ruc, nombre, contacto, telefono, email, activo) VALUES
              (1, '20200000001', 'Proveedor Norte S.A.', 'Elena Ríos', '888111001', 'ventas@pnorte.demo', 1),
              (2, '20200000002', 'Importaciones Pacífico S.A.C.', 'Jorge León', '888111002', 'cotizaciones@ipacifico.demo', 1),
              (3, '20200000003', 'Industrial Centro E.I.R.L.', 'Ana Meza', '888111003', 'pedidos@icentro.demo', 1),
              (4, '20200000004', 'Lubricantes del Sur S.A.', 'Luis Cano', '888111004', 'clientes@lsur.demo', 1);
            INSERT INTO almacenes (id, nombre, ubicacion) VALUES
              (1, 'Almacén Central', 'Sede principal'),
              (2, 'Almacén Planta', 'Planta de operaciones');
            INSERT INTO productos (id, codigo, nombre, categoria, unidad, precio, costo, stock_minimo, activo) VALUES
              (1, 'MAT-001', 'Cable de acero 1/2"', 'Construcción', 'm', 12.5, 8.2, 80, 1),
              (2, 'REP-002', 'Filtro hidráulico HF-7', 'Repuestos', 'und', 85, 52, 12, 1),
              (3, 'REP-003', 'Rodamiento 6205', 'Repuestos', 'und', 34, 19, 20, 1),
              (4, 'LUB-004', 'Aceite ISO 46 (balde)', 'Lubricantes', 'balde', 68, 44, 10, 1),
              (5, 'LLA-005', 'Neumático 12R22.5', 'Llantas', 'und', 540, 390, 8, 1),
              (6, 'REP-006', 'Sensor de presión', 'Repuestos', 'und', 120, 72, 10, 1),
              (7, 'REP-007', 'Filtro de aire AF-9', 'Repuestos', 'und', 45, 26, 15, 1),
              (8, 'REP-008', 'Manguera hidráulica 1"', 'Repuestos', 'm', 28, 15, 40, 1),
              (9, 'LUB-009', 'Grasa EP-2 (caja)', 'Lubricantes', 'caja', 95, 61, 12, 1),
              (10, 'ELE-010', 'Cable eléctrico 3x12 AWG', 'Eléctrico', 'rollo', 160, 105, 6, 1);
            INSERT INTO series_comprobantes (tipo, serie, correlativo) VALUES
              ('factura', 'F001', 3),
              ('boleta', 'B001', 2);
            INSERT INTO parametros (clave, valor, descripcion) VALUES
              ('empresa_nombre', 'Vulpex Manufactura S.A.C.', 'Nombre comercial mostrado en la interfaz'),
              ('moneda', 'USD', 'Moneda base de la demostración'),
              ('igv', '0.18', 'Tasa de IGV usada en cálculos'),
              ('ruc_emisor', '20123456789', 'RUC del emisor para comprobantes simulados'),
              ('razon_social_emisor', 'Vulpex Manufactura S.A.C.', 'Razón social del emisor'),
              ('sunat_ambiente', 'beta-simulado', 'Ambiente SUNAT simulado (no conecta con SUNAT)');
            """);

        // Stock inicial y kardex de apertura.
        var stockInicial = new (long Producto, long Almacen, decimal Cantidad, decimal Costo)[]
        {
            (1, 1, 120, 8.2m), (1, 2, 35, 8.2m),
            (2, 1, 8, 52m), (2, 2, 6, 52m),
            (3, 1, 50, 19m), (3, 2, 15, 19m),
            (4, 1, 18, 44m), (4, 2, 4, 44m),
            (5, 1, 6, 390m), (5, 2, 4, 390m),
            (6, 1, 14, 72m), (6, 2, 3, 72m),
            (7, 1, 30, 26m), (7, 2, 10, 26m),
            (8, 1, 85, 15m), (8, 2, 25, 15m),
            (9, 1, 16, 61m), (9, 2, 8, 61m),
            (10, 1, 9, 105m), (10, 2, 4, 105m),
        };
        foreach (var s in stockInicial)
        {
            Ejecutar(conexion, tx, "INSERT INTO stock (producto_id, almacen_id, cantidad, costo_promedio) VALUES (@p, @a, @c, @costo)", ("@p", s.Producto), ("@a", s.Almacen), ("@c", s.Cantidad), ("@costo", s.Costo));
            Ejecutar(conexion, tx, """
                INSERT INTO movimientos_stock (fecha, producto_id, almacen_id, tipo, cantidad, costo_unitario, motivo, referencia, usuario_id)
                VALUES (@f, @p, @a, 'entrada', @c, @costo, 'Saldo inicial', 'SEED', 1)
                """, ("@f", Fecha(-60)), ("@p", s.Producto), ("@a", s.Almacen), ("@c", s.Cantidad), ("@costo", s.Costo));
        }

        // Pedidos de venta distribuidos en los últimos meses.
        var pedidos = new (long Id, string Numero, long ClienteId, string Fecha, string Estado, int UsuarioId, (long Producto, decimal Cantidad, decimal Precio)[] Lineas)[]
        {
            (1, "PV-0001", 1, Mes(5, 12), "despachado", 2, [(1, 20, 12.5m), (8, 30, 28m)]),
            (2, "PV-0002", 2, Mes(4, 15), "despachado", 2, [(3, 10, 34m), (7, 5, 45m)]),
            (3, "PV-0003", 3, Mes(3, 9), "despachado", 2, [(5, 2, 540m), (4, 5, 68m)]),
            (4, "PV-0004", 4, Mes(2, 18), "confirmado", 2, [(2, 4, 85m), (9, 3, 95m)]),
            (5, "PV-0005", 1, Mes(1, 11), "despachado", 2, [(10, 3, 160m), (6, 2, 120m)]),
            (6, "PV-0006", 3, Mes(0, Math.Max(1, ahora.Day - 3)), "confirmado", 2, [(8, 40, 28m), (7, 4, 45m)]),
            (7, "PV-0007", 4, Mes(0, Math.Max(1, ahora.Day - 1)), "despachado", 2, [(5, 1, 540m), (3, 4, 34m)]),
            (8, "PV-0008", 2, hoy, "borrador", 2, [(1, 10, 12.5m)]),
            (9, "PV-0009", 3, hoy, "anulado", 2, [(9, 2, 95m)]),
        };
        foreach (var p in pedidos)
        {
            var subtotal = p.Lineas.Sum(l => l.Cantidad * l.Precio);
            var igv = Math.Round(subtotal * 0.18m, 2);
            var total = subtotal + igv;
            Ejecutar(conexion, tx, """
                INSERT INTO pedidos_venta (id, numero, cliente_id, fecha, estado, moneda, subtotal, igv, total, usuario_id, observacion)
                VALUES (@id, @num, @cli, @f, @est, 'USD', @sub, @igv, @tot, @usr, 'Pedido de demostración')
                """, ("@id", p.Id), ("@num", p.Numero), ("@cli", p.ClienteId), ("@f", p.Fecha), ("@est", p.Estado), ("@sub", subtotal), ("@igv", igv), ("@tot", total), ("@usr", p.UsuarioId));
            foreach (var l in p.Lineas)
            {
                Ejecutar(conexion, tx, """
                    INSERT INTO pedidos_venta_lineas (pedido_id, producto_id, cantidad, precio_unitario, subtotal)
                    VALUES (@ped, @prod, @cant, @precio, @sub)
                    """, ("@ped", p.Id), ("@prod", l.Producto), ("@cant", l.Cantidad), ("@precio", l.Precio), ("@sub", l.Cantidad * l.Precio));
            }
        }

        // Comprobantes emitidos para pedidos despachados del seed.
        var comprobantes = new (long Id, string Tipo, string Serie, int Numero, long PedidoId, long ClienteId, string Fecha, decimal Subtotal, decimal Igv, decimal Total)[]
        {
            (1, "factura", "F001", 1, 1, 1, Mes(5, 12), 1090m, 196.2m, 1286.2m),
            (2, "boleta", "B001", 1, 2, 2, Mes(4, 15), 565m, 101.7m, 666.7m),
            (3, "factura", "F001", 2, 3, 3, Mes(3, 9), 1420m, 255.6m, 1675.6m),
            (4, "factura", "F001", 3, 5, 1, Mes(1, 11), 720m, 129.6m, 849.6m),
            (5, "boleta", "B001", 2, 7, 4, Mes(0, Math.Max(1, ahora.Day - 1)), 676m, 121.68m, 797.68m),
        };
        foreach (var c in comprobantes)
        {
            Ejecutar(conexion, tx, """
                INSERT INTO comprobantes (id, tipo, serie, numero, fecha, cliente_id, pedido_id, subtotal, igv, total, estado, usuario_id)
                VALUES (@id, @tipo, @serie, @num, @f, @cli, @ped, @sub, @igv, @tot, 'emitido', 2)
                """, ("@id", c.Id), ("@tipo", c.Tipo), ("@serie", c.Serie), ("@num", c.Numero), ("@f", c.Fecha), ("@cli", c.ClienteId), ("@ped", c.PedidoId), ("@sub", c.Subtotal), ("@igv", c.Igv), ("@tot", c.Total));
        }

        // Órdenes de compra.
        var ordenes = new (long Id, string Numero, long ProveedorId, string Fecha, string Estado, (long Producto, decimal Cantidad, decimal Costo)[] Lineas)[]
        {
            (1, "OC-0001", 1, Mes(1, 5), "recibida", [(2, 20, 52m), (4, 20, 44m)]),
            (2, "OC-0002", 2, Fecha(-5), "pendiente", [(5, 4, 390m), (6, 10, 72m)]),
            (3, "OC-0003", 3, Fecha(-15), "anulada", [(8, 100, 15m)]),
            (4, "OC-0004", 4, Fecha(-1), "pendiente", [(9, 10, 61m), (4, 6, 44m)]),
        };
        foreach (var o in ordenes)
        {
            var subtotal = o.Lineas.Sum(l => l.Cantidad * l.Costo);
            var igv = Math.Round(subtotal * 0.18m, 2);
            var total = subtotal + igv;
            Ejecutar(conexion, tx, """
                INSERT INTO ordenes_compra (id, numero, proveedor_id, fecha, estado, moneda, subtotal, igv, total, usuario_id, observacion)
                VALUES (@id, @num, @prov, @f, @est, 'USD', @sub, @igv, @tot, 4, 'Orden de demostración')
                """, ("@id", o.Id), ("@num", o.Numero), ("@prov", o.ProveedorId), ("@f", o.Fecha), ("@est", o.Estado), ("@sub", subtotal), ("@igv", igv), ("@tot", total));
            foreach (var l in o.Lineas)
            {
                Ejecutar(conexion, tx, """
                    INSERT INTO ordenes_compra_lineas (orden_id, producto_id, cantidad, costo_unitario, subtotal)
                    VALUES (@ord, @prod, @cant, @costo, @sub)
                    """, ("@ord", o.Id), ("@prod", l.Producto), ("@cant", l.Cantidad), ("@costo", l.Costo), ("@sub", l.Cantidad * l.Costo));
            }
        }

        // Flota, mantenimiento, RRHH, producción, laboratorio, tareas.
        Ejecutar(conexion, tx, """
            INSERT INTO vehiculos (id, placa, tipo, marca, modelo, anio, estado, horometro, responsable, proximo_mantenimiento, documento_vence) VALUES
              (1, 'ABC-101', 'Camión', 'Volvo', 'FH 460', 2022, 'operativo', 18450.5, 'M. Torres', @m1, @d1),
              (2, 'ABC-102', 'Cargador frontal', 'Caterpillar', '950M', 2021, 'operativo', 10230, 'L. Díaz', @m2, @d2),
              (3, 'ABC-103', 'Excavadora', 'Komatsu', 'PC200', 2020, 'en_taller', 14870, 'R. Salas', @m3, @d3),
              (4, 'ABC-104', 'Camioneta', 'Toyota', 'Hilux', 2023, 'operativo', 32100, 'P. Gómez', @m4, @d4);
            """, ("@m1", Fecha(15)), ("@d1", Fecha(20)), ("@m2", Fecha(30)), ("@d2", Fecha(45)), ("@m3", Fecha(5)), ("@d3", Fecha(3)), ("@m4", Fecha(40)), ("@d4", Fecha(120)));

        Ejecutar(conexion, tx, """
            INSERT INTO mantenimientos (id, vehiculo_id, tipo, descripcion, fecha_inicio, fecha_fin, costo, estado, usuario_id) VALUES
              (1, 3, 'correctivo', 'Cambio de bomba hidráulica y revisión de mangueras', @f1, NULL, 0, 'abierto', 7),
              (2, 1, 'preventivo', 'Servicio de 250 horas: aceite, filtros y frenos', @f2, @f2, 1850, 'cerrado', 7),
              (3, 2, 'preventivo', 'Engrase general y cambio de filtro de aire', @f3, @f3, 920, 'cerrado', 7);
            INSERT INTO empleados (id, documento, nombre, cargo, area, fecha_ingreso, activo, sueldo) VALUES
              (1, '40111222', 'Ana Quispe', 'Operadora de planta', 'Planta', '2024-03-15', 1, 2800),
              (2, '40222333', 'Luis Ramos', 'Técnico de mantenimiento', 'Flota', '2025-01-20', 1, 3100),
              (3, '40333444', 'Carla Núñez', 'Analista de laboratorio', 'Laboratorio', '2023-06-01', 1, 3300),
              (4, '40444555', 'Jorge Salas', 'Chofer', 'Logística', '2024-08-11', 1, 2600),
              (5, '40555666', 'María Torres', 'Supervisora de almacén', 'Almacén', '2022-02-07', 1, 3800),
              (6, '40666777', 'Pedro Gómez', 'Auxiliar de planta', 'Planta', '2025-05-05', 1, 2200);
            """, ("@f1", Fecha(-2)), ("@f2", Fecha(-20)), ("@f3", Fecha(-45)));

        for (var i = 1; i <= 6; i++)
        {
            var estado = i == 6 ? "falta" : "presente";
            var horas = i == 6 ? 0 : 8;
            Ejecutar(conexion, tx, "INSERT INTO asistencias (empleado_id, fecha, estado, horas, observacion) VALUES (@e, @f, @es, @h, @o)",
                ("@e", i), ("@f", hoy), ("@es", estado), ("@h", horas), ("@o", i == 6 ? "Permiso personal informado" : "Turno completo"));
        }

        Ejecutar(conexion, tx, """
            INSERT INTO ordenes_produccion (id, numero, producto_id, cantidad_planificada, cantidad_producida, merma, estado, fecha_inicio, fecha_fin, responsable, observacion, usuario_id) VALUES
              (1, 'OP-0001', 2, 40, 38, 2, 'terminada', @f1, @f2, 'Ana Quispe', 'Lote de filtros hidráulicos', 7),
              (2, 'OP-0002', 8, 200, 185, 5, 'terminada', @f2, @f3, 'Pedro Gómez', 'Mangueras hidráulicas 1 pulgada', 7),
              (3, 'OP-0003', 4, 60, 0, 0, 'en_proceso', @f3, NULL, 'Ana Quispe', 'Baldes de aceite ISO 46', 7),
              (4, 'OP-0004', 7, 120, 0, 0, 'planificada', @f3, NULL, 'Pedro Gómez', 'Filtros de aire AF-9', 7);
            INSERT INTO inspecciones_calidad (orden_id, producto_id, fecha, muestra, resultado, defectos, observacion, responsable, usuario_id) VALUES
              (1, 2, @f2, 'M-001', 'aprobado', '', 'Inspección visual y prueba de presión conforme', 'Carla Núñez', 7),
              (2, 8, @f3, 'M-002', 'observado', '1 unidad con longitud corta', 'Se separó la unidad observada', 'Carla Núñez', 7);
            INSERT INTO tareas (id, titulo, descripcion, responsable_id, prioridad, estado, fecha_limite, creado_en) VALUES
              (1, 'Revisar stock crítico de repuestos', 'Coordinar reposición con logística', 3, 'alta', 'pendiente', @d1, @hoy),
              (2, 'Cerrar mantenimiento de Excavadora 03', 'Validar costos y repuestos usados', 7, 'alta', 'en_progreso', @d2, @hoy),
              (3, 'Actualizar precios de venta', 'Revisar margen de línea de lubricantes', 2, 'media', 'pendiente', @d3, @hoy),
              (4, 'Preparar reporte mensual de producción', 'Consolidar partes por planta', 4, 'media', 'completada', @d4, @hoy);
            INSERT INTO lotes (producto_id, almacen_id, codigo, cantidad, costo_unitario, fecha_vencimiento, fecha_ingreso) VALUES
              (2, 1, 'L-FL-2401', 8, 52, @l1, @f1),
              (4, 1, 'L-AC-2402', 18, 44, @l2, @f1),
              (9, 1, 'L-GR-2403', 16, 61, @l3, @f1);
            INSERT INTO auditoria (fecha, usuario_id, usuario, accion, entidad, entidad_id, detalle) VALUES
              (@f, 1, 'admin', 'SEMILLA', 'sistema', 'seed', 'Datos ficticios de demostración cargados');
            """, ("@l1", Fecha(45)), ("@l2", Fecha(20)), ("@l3", Fecha(90)), ("@f1", Fecha(-3)), ("@f2", Fecha(-2)), ("@f3", hoy), ("@d1", Fecha(2)), ("@d2", Fecha(1)), ("@d3", Fecha(5)), ("@d4", Fecha(-1)), ("@hoy", ahora.ToString("s")), ("@f", ahora.ToString("s")));

        SembrarAmpliado(conexion, tx, ahora, hoy, Fecha, Mes);

        tx.Commit();
    }

    private static void SembrarAmpliado(SqliteConnection conexion, SqliteTransaction tx, DateTime ahora, string hoy,
        Func<int, string> Fecha, Func<int, int, string> Mes)
    {
        // --- Catálogos ampliados ---
        Ejecutar(conexion, tx, """
            INSERT INTO clientes (id, documento, nombre, contacto, telefono, email, direccion, activo) VALUES
              (5, '20100000005', 'Comercializadora Pacífico S.A.C.', 'Julia Paredes', '999111005', 'compras@pacifico.demo', 'Av. Grau 410', 1),
              (6, '20100000006', 'Transportes Cumbres S.A.', 'Raúl Mendoza', '999111006', 'operaciones@cumbres.demo', 'Carretera Central km 12', 1),
              (7, '20100000007', 'Servicios Mineros Altiplano S.A.C.', 'Nora Huamán', '999111007', 'proyectos@altiplano.demo', 'Av. República 88', 1),
              (8, '20100000008', 'Constructora Río Verde S.A.C.', 'Iván Castillo', '999111008', 'obras@rioverde.demo', 'Calle Los Pinos 220', 1),
              (9, '20100000009', 'Ferretería Industrial Norte E.I.R.L.', 'Cecilia León', '999111009', 'ventas@finorte.demo', 'Jr. Comercio 155', 1),
              (10, '20100000010', 'Agroexportadora del Valle S.A.', 'Pedro Ríos', '999111010', 'compras@avalle.demo', 'Panamericana Sur km 32', 1),
              (11, '20100000011', 'Industrial Andina de Aceros S.A.C.', 'Rosa Chávez', '999111011', 'compras@iacero.demo', 'Av. Industrial 510', 1),
              (12, '20100000012', 'Compañía de Servicios Portuarios S.A.', 'Luis Farfán', '999111012', 'logistica@cspuerto.demo', 'Muelle Sur 1', 1),
              (13, '20100000013', 'Textiles del Sur S.A.C.', 'Hilda Zavaleta', '999111013', 'compras@textilsur.demo', 'Av. Evitamiento 80', 1),
              (14, '20100000014', 'Maderas y Embalajes del Perú S.A.', 'Jorge Arce', '999111014', 'ventas@maderaperu.demo', 'Calle Madera 19', 1),
              (15, '20100000015', 'Servicios Logísticos Ucayali S.A.C.', 'Karla Soria', '999111015', 'operaciones@slucayali.demo', 'Av. Aviación 300', 1),
              (16, '20100000016', 'Ingeniería y Construcción Centro S.A.', 'Alberto Quispe', '999111016', 'gerencia@iccentro.demo', 'Av. Central 625', 1),
              (17, '20100000017', 'Minera Esperanza Sur S.A.C.', 'Mariana Tello', '999111017', 'compras@esperanza.demo', 'Carretera a Mina 3', 1),
              (18, '20100000018', 'Comercializadora Amazonas E.I.R.L.', 'Víctor Paz', '999111018', 'ventas@amazonas.demo', 'Jr. Amazonas 142', 1),
              (19, '20100000019', 'Alquileres de Maquinaria Pesada S.A.', 'Sandra Vega', '999111019', 'cotizaciones@alquilerpesado.demo', 'Av. Maquinarias 77', 1),
              (20, '20100000020', 'Planta de Alimentos del Norte S.A.C.', 'Omar Guevara', '999111020', 'compras@alimentosnorte.demo', 'Av. Perú 912', 1);
            INSERT INTO proveedores (id, ruc, nombre, contacto, telefono, email, activo) VALUES
              (5, '20200000005', 'Aceros Industriales del Perú S.A.C.', 'Patricia Soto', '888111005', 'ventas@acerosperu.demo', 1),
              (6, '20200000006', 'Repuestos Hidráulicos Lima S.A.', 'Esteban Ruiz', '888111006', 'cotizaciones@rephidraulicos.demo', 1),
              (7, '20200000007', 'Lubricantes Andinos E.I.R.L.', 'Mónica Salazar', '888111007', 'pedidos@lubandinos.demo', 1),
              (8, '20200000008', 'Neumáticos del Pacífico S.A.C.', 'Gustavo Ponce', '888111008', 'ventas@neumaticosdelpacifico.demo', 1),
              (9, '20200000009', 'Distribuidora Eléctrica Sur S.A.', 'Daniela Flores', '888111009', 'clientes@delsur.demo', 1),
              (10, '20200000010', 'Seguridad Industrial Total S.A.C.', 'Rafael Cárdenas', '888111010', 'ventas@seguridadtotal.demo', 1),
              (11, '20200000011', 'Química Minera Andina S.A.C.', 'Silvia Arenas', '888111011', 'comercial@quimicaminera.demo', 1),
              (12, '20200000012', 'Suministros Técnicos del Centro S.A.C.', 'Hugo Palomino', '888111012', 'pedidos@sumtecnicos.demo', 1);
            INSERT INTO almacenes (id, nombre, ubicacion) VALUES
              (3, 'Almacén Mina', 'Zona de operaciones');
            INSERT INTO productos (id, codigo, nombre, categoria, unidad, precio, costo, stock_minimo, activo) VALUES
              (11, 'REP-011', 'Kit de sellos hidráulicos', 'Repuestos', 'kit', 145, 92, 6, 1),
              (12, 'REP-012', 'Bomba de agua diésel', 'Repuestos', 'und', 680, 460, 2, 1),
              (13, 'REP-013', 'Correa trapezoidal B-58', 'Repuestos', 'und', 38, 22, 15, 1),
              (14, 'LUB-014', 'Aceite 15W-40 (balde)', 'Lubricantes', 'balde', 82, 55, 12, 1),
              (15, 'LUB-015', 'Refrigerante concentrado (galón)', 'Lubricantes', 'gal', 46, 29, 10, 1),
              (16, 'LLA-016', 'Neumático 295/80R22.5', 'Llantas', 'und', 610, 455, 6, 1),
              (17, 'LLA-017', 'Cámara radial 12R22.5', 'Llantas', 'und', 95, 62, 8, 1),
              (18, 'ELE-018', 'Cable THW 12 AWG (rollo)', 'Eléctrico', 'rollo', 185, 120, 5, 1),
              (19, 'ELE-019', 'Reflector LED 100W', 'Eléctrico', 'und', 240, 155, 6, 1),
              (20, 'ELE-020', 'Batería 12V 150Ah', 'Eléctrico', 'und', 520, 360, 2, 1),
              (21, 'ELE-021', 'Foco halógeno H4', 'Eléctrico', 'und', 28, 16, 20, 1),
              (22, 'ELE-022', 'Cable de potencia 14 mm', 'Eléctrico', 'm', 24, 14, 30, 1),
              (23, 'SEG-023', 'Casco con barbiquejo', 'Seguridad', 'und', 42, 25, 20, 1),
              (24, 'SEG-024', 'Lentes de seguridad', 'Seguridad', 'und', 18, 9, 30, 1),
              (25, 'SEG-025', 'Guantes anticorte', 'Seguridad', 'par', 26, 14, 25, 1),
              (26, 'SEG-026', 'Respirador con filtro P100', 'Seguridad', 'und', 65, 38, 12, 1),
              (27, 'HER-027', 'Taladro percutor 850W', 'Herramientas', 'und', 390, 265, 3, 1),
              (28, 'HER-028', 'Juego de llaves mixtas 14 piezas', 'Herramientas', 'juego', 210, 140, 4, 1),
              (29, 'CON-029', 'Cemento Portland (bolsa 42.5 kg)', 'Construcción', 'bolsa', 15, 10, 50, 1),
              (30, 'QUI-030', 'Reactivo de flotación X-343', 'Química', 'lt', 120, 78, 8, 1);
            """);

        decimal PrecioProducto(long id) => id switch
        {
            1 => 12.5m, 2 => 85m, 3 => 34m, 4 => 68m, 5 => 540m, 6 => 120m, 7 => 45m, 8 => 28m, 9 => 95m, 10 => 160m,
            11 => 145m, 12 => 680m, 13 => 38m, 14 => 82m, 15 => 46m, 16 => 610m, 17 => 95m, 18 => 185m, 19 => 240m, 20 => 520m,
            21 => 28m, 22 => 24m, 23 => 42m, 24 => 18m, 25 => 26m, 26 => 65m, 27 => 390m, 28 => 210m, 29 => 15m, 30 => 120m,
            _ => 50m,
        };
        decimal CostoProducto(long id) => id switch
        {
            1 => 8.2m, 2 => 52m, 3 => 19m, 4 => 44m, 5 => 390m, 6 => 72m, 7 => 26m, 8 => 15m, 9 => 61m, 10 => 105m,
            11 => 92m, 12 => 460m, 13 => 22m, 14 => 55m, 15 => 29m, 16 => 455m, 17 => 62m, 18 => 120m, 19 => 155m, 20 => 360m,
            21 => 16m, 22 => 14m, 23 => 25m, 24 => 9m, 25 => 14m, 26 => 38m, 27 => 265m, 28 => 140m, 29 => 10m, 30 => 78m,
            _ => 30m,
        };

        var stockNuevos = new (long Producto, long Almacen, decimal Cantidad)[]
        {
            (11, 1, 2), (11, 2, 8), (11, 3, 4), (12, 1, 3), (12, 2, 2), (12, 3, 1),
            (13, 1, 24), (13, 2, 16), (13, 3, 8), (14, 1, 18), (14, 2, 12), (14, 3, 6),
            (15, 1, 14), (15, 2, 10), (15, 3, 4), (16, 1, 4), (16, 2, 6), (16, 3, 2),
            (17, 1, 12), (17, 2, 8), (17, 3, 4), (18, 1, 7), (18, 2, 4), (18, 3, 2),
            (19, 1, 9), (19, 2, 6), (19, 3, 3), (20, 1, 1), (20, 2, 4), (20, 3, 2),
            (21, 1, 36), (21, 2, 20), (21, 3, 10), (22, 1, 55), (22, 2, 35), (22, 3, 20),
            (23, 1, 30), (23, 2, 18), (23, 3, 12), (24, 1, 45), (24, 2, 25), (24, 3, 15),
            (25, 1, 38), (25, 2, 22), (25, 3, 10), (26, 1, 16), (26, 2, 10), (26, 3, 6),
            (27, 1, 1), (27, 2, 4), (27, 3, 2), (28, 1, 6), (28, 2, 5), (28, 3, 3),
            (29, 1, 65), (29, 2, 40), (29, 3, 25), (30, 1, 5), (30, 2, 9), (30, 3, 6),
        };
        foreach (var s in stockNuevos)
        {
            Ejecutar(conexion, tx, "INSERT INTO stock (producto_id, almacen_id, cantidad, costo_promedio) VALUES (@p, @a, @c, @costo)",
                ("@p", s.Producto), ("@a", s.Almacen), ("@c", s.Cantidad), ("@costo", CostoProducto(s.Producto)));
            Ejecutar(conexion, tx, """
                INSERT INTO movimientos_stock (fecha, producto_id, almacen_id, tipo, cantidad, costo_unitario, motivo, referencia, usuario_id)
                VALUES (@f, @p, @a, 'entrada', @c, @costo, 'Saldo inicial', 'SEED', 1)
                """, ("@f", Fecha(-90)), ("@p", s.Producto), ("@a", s.Almacen), ("@c", s.Cantidad), ("@costo", CostoProducto(s.Producto)));
        }

        // --- Pedidos de venta, comprobantes y cobranzas de los últimos 6 meses ---
        var lineasPorPedido = new Dictionary<long, List<(long Producto, decimal Cantidad, decimal Precio)>>();
        var pedidosDespachados = new List<(long Id, long ClienteId, string Fecha, decimal Subtotal, decimal Igv, decimal Total)>();
        for (var i = 10; i <= 39; i++)
        {
            var clienteId = ((i - 10) % 20) + 1;
            var mesesAtras = (i - 10) % 6;
            var dia = 4 + ((i * 7) % 22);
            if (mesesAtras == 0) dia = Math.Max(1, Math.Min(ahora.Day, 1 + ((i * 3) % Math.Max(1, ahora.Day))));
            var fecha = Mes(mesesAtras, dia);
            var estado = (i % 10) switch
            {
                6 => "confirmado",
                7 => "borrador",
                8 => "anulado",
                9 => "confirmado",
                _ => "despachado",
            };
            var lineas = new List<(long Producto, decimal Cantidad, decimal Precio)>();
            var nLineas = 1 + (i % 3);
            for (var j = 0; j < nLineas; j++)
            {
                var productoId = 1 + ((i * 3 + j * 7) % 30);
                var cantidad = 1 + ((i + j * 3) % 6);
                lineas.Add((productoId, cantidad, PrecioProducto(productoId)));
            }
            var subtotal = Math.Round(lineas.Sum(l => l.Cantidad * l.Precio), 2, MidpointRounding.AwayFromZero);
            var igv = Math.Round(subtotal * 0.18m, 2, MidpointRounding.AwayFromZero);
            var total = subtotal + igv;
            var numero = $"PV-{i:0000}";
            Ejecutar(conexion, tx, """
                INSERT INTO pedidos_venta (id, numero, cliente_id, fecha, estado, moneda, subtotal, igv, total, usuario_id, observacion)
                VALUES (@id, @num, @cli, @f, @est, 'USD', @sub, @igv, @tot, 2, 'Pedido de demostración')
                """, ("@id", i), ("@num", numero), ("@cli", clienteId), ("@f", fecha), ("@est", estado),
                ("@sub", subtotal), ("@igv", igv), ("@tot", total));
            foreach (var l in lineas)
            {
                Ejecutar(conexion, tx, """
                    INSERT INTO pedidos_venta_lineas (pedido_id, producto_id, cantidad, precio_unitario, subtotal)
                    VALUES (@ped, @prod, @cant, @precio, @sub)
                    """, ("@ped", i), ("@prod", l.Producto), ("@cant", l.Cantidad), ("@precio", l.Precio), ("@sub", l.Cantidad * l.Precio));
            }
            lineasPorPedido[i] = lineas;
            if (estado == "despachado") pedidosDespachados.Add((i, clienteId, fecha, subtotal, igv, total));
        }

        var nuevosComprobantes = new List<(long Id, long PedidoId, long ClienteId, string Fecha, decimal Total)>();
        var numFactura = 3;
        var numBoleta = 2;
        var candidatos = pedidosDespachados.OrderBy(p => p.Id).Take(16).ToList();
        for (var k = 0; k < candidatos.Count; k++)
        {
            var c = candidatos[k];
            var id = 6 + k;
            var esBoleta = k % 3 == 2;
            var tipo = esBoleta ? "boleta" : "factura";
            var serie = esBoleta ? "B001" : "F001";
            var numero = esBoleta ? ++numBoleta : ++numFactura;
            var estado = k == candidatos.Count - 1 ? "anulado" : "emitido";
            Ejecutar(conexion, tx, """
                INSERT INTO comprobantes (id, tipo, serie, numero, fecha, cliente_id, pedido_id, subtotal, igv, total, estado, usuario_id)
                VALUES (@id, @tipo, @serie, @num, @f, @cli, @ped, @sub, @igv, @tot, @est, 2)
                """, ("@id", id), ("@tipo", tipo), ("@serie", serie), ("@num", numero), ("@f", c.Fecha), ("@cli", c.ClienteId),
                ("@ped", c.Id), ("@sub", c.Subtotal), ("@igv", c.Igv), ("@tot", c.Total), ("@est", estado));
            if (estado == "emitido") nuevosComprobantes.Add((id, c.Id, c.ClienteId, c.Fecha, c.Total));
        }
        Ejecutar(conexion, tx, "UPDATE series_comprobantes SET correlativo = @v WHERE tipo = 'factura'", ("@v", numFactura));
        Ejecutar(conexion, tx, "UPDATE series_comprobantes SET correlativo = @v WHERE tipo = 'boleta'", ("@v", numBoleta));

        var cobros = new (long? ComprobanteId, decimal Monto, string Fecha, string Medio, string Referencia)[]
        {
            (6, 0.40m, Fecha(-18), "Transferencia", "TRF-884201"),
            (7, 0.25m, Fecha(-12), "Transferencia", "TRF-884215"),
            (8, 0.60m, Fecha(-9), "Cheque", "CHQ-002145"),
            (10, 0.50m, Fecha(-5), "Transferencia", "TRF-884290"),
            (11, 0.20m, Fecha(-2), "Efectivo", "CAJA-0198"),
        };
        foreach (var c in cobros)
        {
            var comp = nuevosComprobantes.FirstOrDefault(x => x.Id == c.ComprobanteId);
            if (comp.Id == 0) continue;
            var monto = Math.Round(comp.Total * c.Monto, 2, MidpointRounding.AwayFromZero);
            Ejecutar(conexion, tx, """
                INSERT INTO pagos (tipo, comprobante_id, fecha, monto, medio, referencia, nota, usuario_id)
                VALUES ('cobro', @c, @f, @m, @me, @ref, 'Cobro parcial de demostración', 2)
                """, ("@c", c.ComprobanteId), ("@f", c.Fecha), ("@m", monto), ("@me", c.Medio), ("@ref", c.Referencia));
        }
        if (nuevosComprobantes.Count >= 6)
        {
            var c7 = nuevosComprobantes.First(x => x.Id == 7);
            var c9 = nuevosComprobantes.First(x => x.Id == 9);
            var credito = Math.Round(c7.Total * 0.05m, 2, MidpointRounding.AwayFromZero);
            var debito = Math.Round(c9.Total * 0.03m, 2, MidpointRounding.AwayFromZero);
            Ejecutar(conexion, tx, """
                INSERT INTO notas_comprobante (comprobante_id, tipo, motivo, monto, fecha, usuario_id)
                VALUES (7, 'credito', 'Descuento comercial por volumen', @m, @f, 2),
                       (9, 'debito', 'Diferencia de tipo de cambio', @d, @f, 2)
                """, ("@m", credito), ("@d", debito), ("@f", Fecha(-3)));
        }

        // --- Devoluciones de ventas ---
        var devoluciones = pedidosDespachados.OrderBy(p => p.Id).Skip(2).Take(2).ToList();
        foreach (var p in devoluciones)
        {
            var linea = lineasPorPedido[p.Id][0];
            var cantidad = Math.Min(1, linea.Cantidad);
            var monto = Math.Round(cantidad * linea.Precio, 2, MidpointRounding.AwayFromZero);
            Ejecutar(conexion, tx, """
                INSERT INTO devoluciones (pedido_id, producto_id, cantidad, motivo, monto, fecha, usuario_id)
                VALUES (@p, @prod, @c, 'Producto observado en recepción', @m, @f, 2)
                """, ("@p", p.Id), ("@prod", linea.Producto), ("@c", cantidad), ("@m", monto), ("@f", Fecha(-4)));
        }

        // --- Compras y pagos a proveedores ---
        var ordenesRecibidas = new List<(long Id, string Numero, decimal Total, string Fecha)>();
        for (var i = 5; i <= 14; i++)
        {
            var proveedorId = 5 + ((i - 5) % 8);
            var fecha = Fecha(-((i - 5) * 7 + 3));
            var estado = i <= 10 ? "recibida" : i <= 12 ? "pendiente" : i == 13 ? "anulada" : "pendiente";
            var lineas = new List<(long Producto, decimal Cantidad, decimal Costo)>();
            var nLineas = 2 + (i % 2);
            for (var j = 0; j < nLineas; j++)
            {
                var productoId = 11 + ((i * 2 + j * 5) % 20);
                lineas.Add((productoId, 2 + ((i + j) % 8), CostoProducto(productoId)));
            }
            var subtotal = Math.Round(lineas.Sum(l => l.Cantidad * l.Costo), 2, MidpointRounding.AwayFromZero);
            var igv = Math.Round(subtotal * 0.18m, 2, MidpointRounding.AwayFromZero);
            var total = subtotal + igv;
            var numero = $"OC-{i:0000}";
            Ejecutar(conexion, tx, """
                INSERT INTO ordenes_compra (id, numero, proveedor_id, fecha, estado, moneda, subtotal, igv, total, usuario_id, observacion)
                VALUES (@id, @num, @prov, @f, @est, 'USD', @sub, @igv, @tot, 4, 'Orden de demostración')
                """, ("@id", i), ("@num", numero), ("@prov", proveedorId), ("@f", fecha), ("@est", estado),
                ("@sub", subtotal), ("@igv", igv), ("@tot", total));
            foreach (var l in lineas)
            {
                Ejecutar(conexion, tx, """
                    INSERT INTO ordenes_compra_lineas (orden_id, producto_id, cantidad, costo_unitario, subtotal)
                    VALUES (@ord, @prod, @cant, @costo, @sub)
                    """, ("@ord", i), ("@prod", l.Producto), ("@cant", l.Cantidad), ("@costo", l.Costo), ("@sub", l.Cantidad * l.Costo));
            }
            if (estado == "recibida") ordenesRecibidas.Add((i, numero, total, fecha));
        }
        foreach (var o in ordenesRecibidas.Take(5))
        {
            var porcentaje = o.Id == 6 ? 1m : o.Id == 7 ? 0.35m : 0.50m;
            var monto = Math.Round(o.Total * porcentaje, 2, MidpointRounding.AwayFromZero);
            Ejecutar(conexion, tx, """
                INSERT INTO pagos (tipo, orden_compra_id, fecha, monto, medio, referencia, nota, usuario_id)
                VALUES ('pago', @o, @f, @m, 'Transferencia', @ref, 'Pago a proveedor de demostración', 4)
                """, ("@o", o.Id), ("@f", Fecha(-(int)((o.Id - 5) * 7 + 1))), ("@m", monto), ("@ref", $"TRF-OC-{o.Id:000}"));
        }

        // --- Requerimientos de compra ---
        Ejecutar(conexion, tx, """
            INSERT INTO requerimientos (id, numero, descripcion, area, monto_estimado, estado, solicitante_id, aprobador_id, motivo_rechazo, fecha, decidido_en) VALUES
              (1, 'REQ-0001', 'Repuestos críticos para bomba de agua de planta', 'Mantenimiento', 1850, 'aprobado', 7, 5, NULL, @f1, @d1),
              (2, 'REQ-0002', 'Lubricantes y filtros para flota de camiones', 'Logística', 3200, 'aprobado', 4, 5, NULL, @f2, @d2),
              (3, 'REQ-0003', 'Renovación de licencias de software de diseño', 'TI', 9800, 'rechazado', 2, 5, 'Presupuesto excedido para el trimestre', @f3, @d3),
              (4, 'REQ-0004', 'Equipo de protección personal para nueva cuadrilla', 'Seguridad', 2450, 'pendiente', 7, NULL, NULL, @f4, NULL),
              (5, 'REQ-0005', 'Herramientas manuales para taller de mantenimiento', 'Mantenimiento', 1290, 'aprobado', 7, 1, NULL, @f5, @d5),
              (6, 'REQ-0006', 'Reactivos de laboratorio para campaña de muestras', 'Laboratorio', 4100, 'pendiente', 4, NULL, NULL, @f6, NULL),
              (7, 'REQ-0007', 'Servicio de calibración de balanza de plataforma', 'Operaciones', 1650, 'rechazado', 2, 5, 'Contrato vigente cubre el servicio', @f7, @d7),
              (8, 'REQ-0008', 'Repuestos de neumáticos para temporada de lluvias', 'Logística', 5400, 'aprobado', 4, 5, NULL, @f8, @d8);
            """, ("@f1", Fecha(-42)), ("@d1", Fecha(-40)), ("@f2", Fecha(-35)), ("@d2", Fecha(-34)),
            ("@f3", Fecha(-28)), ("@d3", Fecha(-27)), ("@f4", Fecha(-12)), ("@f5", Fecha(-20)), ("@d5", Fecha(-19)),
            ("@f6", Fecha(-9)), ("@f7", Fecha(-16)), ("@d7", Fecha(-15)), ("@f8", Fecha(-6)), ("@d8", Fecha(-5)));

        // --- Flota ampliada: eventos y más unidades ---
        Ejecutar(conexion, tx, """
            INSERT INTO vehiculos (id, placa, tipo, marca, modelo, anio, estado, horometro, responsable, proximo_mantenimiento, documento_vence) VALUES
              (5, 'ABC-105', 'Camión', 'Mercedes-Benz', 'Actros 2646', 2022, 'operativo', 21450.0, 'J. Paredes', @m5, @d5),
              (6, 'ABC-106', 'Camioneta', 'Toyota', 'Hilux 4x4', 2024, 'operativo', 18760.0, 'S. Rojas', @m6, @d6),
              (7, 'ABC-107', 'Camión cisterna', 'Volvo', 'FMX 440', 2021, 'operativo', 28900.0, 'C. Dávila', @m7, @d7),
              (8, 'ABC-108', 'Cargador frontal', 'Komatsu', 'WA320', 2023, 'en_taller', 6420.0, 'F. Lozano', @m8, @d8),
              (9, 'ABC-109', 'Excavadora', 'Caterpillar', '320D', 2020, 'operativo', 19230.0, 'M. Chávez', @m9, @d9),
              (10, 'ABC-110', 'Camión', 'Volvo', 'FH 500', 2023, 'operativo', 15400.0, 'A. Huanca', @m10, @d10),
              (11, 'ABC-111', 'Minibús', 'Toyota', 'Hiace', 2023, 'operativo', 43200.0, 'R. Campos', @m11, @d11),
              (12, 'ABC-112', 'Camioneta', 'Mitsubishi', 'L200', 2022, 'inactivo', 31800.0, 'P. Zapata', @m12, @d12);
            """, ("@m5", Fecha(12)), ("@d5", Fecha(25)), ("@m6", Fecha(28)), ("@d6", Fecha(35)),
            ("@m7", Fecha(9)), ("@d7", Fecha(18)), ("@m8", Fecha(4)), ("@d8", Fecha(8)),
            ("@m9", Fecha(21)), ("@d9", Fecha(40)), ("@m10", Fecha(16)), ("@d10", Fecha(60)),
            ("@m11", Fecha(33)), ("@d11", Fecha(70)), ("@m12", Fecha(50)), ("@d12", Fecha(27)));

        var eventosFlota = new (long VehiculoId, string Tipo, int Dias, string Detalle, decimal? Galones, decimal? Importe, decimal? Horometro, int Conforme)[]
        {
            (1, "checklist", -1, "Inspección pre-viaje conforme", null, null, 18450.5m, 1),
            (1, "combustible", -3, "Carga de diésel grifo norte", 45m, 742.5m, null, 1),
            (2, "horometro", -2, "Lectura de fin de turno", null, null, 10230m, 1),
            (3, "checklist", -1, "Fuga hidráulica en manguera secundaria", null, null, 14870m, 0),
            (4, "combustible", -4, "Tanque lleno", 28m, 462m, 32100m, 1),
            (5, "combustible", -2, "Carga completa para ruta mina", 62m, 1023m, 21450m, 1),
            (6, "horometro", -5, "Revisión de tablero", null, null, 18760m, 1),
            (7, "combustible", -6, "Carga de diésel", 70m, 1155m, 28900m, 1),
            (8, "checklist", -1, "Ingreso a taller por falla en hidráulico", null, null, 6420m, 0),
            (9, "horometro", -3, "Cierre de jornada", null, null, 19230m, 1),
            (10, "combustible", -7, "Carga completa", 58m, 957m, 15400m, 1),
            (11, "checklist", -2, "Revisión de neumáticos y luces", null, null, 43200m, 1),
        };
        foreach (var e in eventosFlota)
        {
            Ejecutar(conexion, tx, """
                INSERT INTO flota_eventos (vehiculo_id, tipo, fecha, detalle, galones, importe, horometro, conforme, usuario_id)
                VALUES (@v, @t, @f, @d, @g, @i, @h, @c, 7)
                """, ("@v", e.VehiculoId), ("@t", e.Tipo), ("@f", Fecha(e.Dias)), ("@d", e.Detalle),
                ("@g", e.Galones), ("@i", e.Importe), ("@h", e.Horometro), ("@c", e.Conforme));
        }

        // --- Empleados adicionales, asistencia y novedades ---
        Ejecutar(conexion, tx, """
            INSERT INTO empleados (id, documento, nombre, cargo, area, fecha_ingreso, activo, sueldo) VALUES
              (7, '40777888', 'Rosa Huamán', 'Analista de logística', 'Logística', '2024-05-13', 1, 3200),
              (8, '40888999', 'Edwin Castro', 'Operador de camión', 'Logística', '2023-11-06', 1, 2900),
              (9, '40999000', 'Fiorella Paredes', 'Asistente administrativa', 'Administración', '2025-02-17', 1, 2400),
              (10, '41000111', 'Marco Salazar', 'Técnico electricista', 'Mantenimiento', '2024-08-01', 1, 3150),
              (11, '41111222', 'Lucía Torres', 'Supervisora de seguridad', 'Seguridad', '2023-04-10', 1, 4100),
              (12, '41222333', 'Víctor Quispe', 'Operador de planta', 'Planta', '2025-01-08', 1, 2700),
              (13, '41333444', 'Diana Flores', 'Analista de calidad', 'Calidad', '2024-09-23', 1, 3400),
              (14, '41444555', 'Jorge Medina', 'Almacenero', 'Almacén', '2024-03-18', 1, 2550),
              (15, '41555666', 'Paola Ramos', 'Coordinadora de RRHH', 'RRHH', '2023-07-12', 1, 3900);
            """);

        for (var dia = 1; dia <= 14; dia++)
        {
            var d = ahora.AddDays(-dia);
            if (d.DayOfWeek == DayOfWeek.Sunday) continue;
            var fecha = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            for (var e = 1; e <= 15; e++)
            {
                var seed = dia * 17 + e * 31;
                var estado = seed % 13 == 0 ? "falta" : seed % 11 == 0 ? "permiso" : seed % 29 == 0 ? "vacaciones" : "presente";
                var horas = estado == "presente" ? 8 : estado == "permiso" ? 4 : 0;
                var obs = estado == "presente" ? "Turno completo" : estado == "falta" ? "Inasistencia registrada" : estado == "permiso" ? "Permiso personal" : "Vacaciones programadas";
                Ejecutar(conexion, tx, """
                    INSERT OR IGNORE INTO asistencias (empleado_id, fecha, estado, horas, observacion)
                    VALUES (@e, @f, @es, @h, @o)
                    """, ("@e", e), ("@f", fecha), ("@es", estado), ("@h", horas), ("@o", obs));
            }
        }
        var hoyExtra = new (long EmpleadoId, string Estado, decimal Horas, string Observacion)[]
        {
            (7, "presente", 8, "Turno completo"), (8, "presente", 8, "Ruta programada"), (9, "presente", 8, "Turno completo"),
            (10, "presente", 8, "Mantenimiento preventivo"), (11, "falta", 0, "Comisión externa no registrada"), (12, "permiso", 4, "Trámite personal"),
            (13, "presente", 8, "Turno completo"), (14, "presente", 8, "Inventario cíclico"), (15, "presente", 8, "Turno completo"),
        };
        foreach (var a in hoyExtra)
        {
            Ejecutar(conexion, tx, """
                INSERT OR IGNORE INTO asistencias (empleado_id, fecha, estado, horas, observacion)
                VALUES (@e, @f, @es, @h, @o)
                """, ("@e", a.EmpleadoId), ("@f", hoy), ("@es", a.Estado), ("@h", a.Horas), ("@o", a.Observacion));
        }

        var novedades = new (long EmpleadoId, string Tipo, string Fecha, decimal? Horas, decimal Monto, string Detalle)[]
        {
            (1, "hora_extra", Mes(1, 14), 6m, 180m, "Turno adicional en cierre de mes"),
            (2, "hora_extra", Mes(1, 18), 4m, 130m, "Apoyo en inventario físico"),
            (3, "vacacion", Mes(1, 10), 40m, 0m, "Vacaciones programadas"),
            (4, "adelanto", Mes(1, 22), null, 400m, "Adelanto de sueldo"),
            (5, "examen_medico", Mes(1, 2), null, 0m, "Examen médico ocupacional anual"),
            (6, "contrato", Mes(1, 15), null, 0m, "Renovación de contrato"),
            (2, "hora_extra", hoy, 5m, 155m, "Mantenimiento de flota"),
            (3, "hora_extra", hoy, 3m, 95m, "Cierre de análisis de laboratorio"),
            (5, "adelanto", hoy, null, 250m, "Adelanto de utilidades"),
            (8, "hora_extra", hoy, 4m, 110m, "Viaje adicional a mina"),
            (10, "adelanto", hoy, null, 300m, "Adelanto de sueldo"),
            (12, "vacacion", hoy, 24m, 0m, "Vacaciones aprobadas"),
            (7, "contrato", Mes(2, 20), null, 0m, "Renovación de contrato"),
            (13, "examen_medico", Mes(2, 12), null, 0m, "Evaluación médica periódica"),
        };
        foreach (var n in novedades)
        {
            Ejecutar(conexion, tx, """
                INSERT INTO novedades_rrhh (empleado_id, tipo, fecha, horas, monto, detalle, usuario_id)
                VALUES (@e, @t, @f, @h, @m, @d, 6)
                """, ("@e", n.EmpleadoId), ("@t", n.Tipo), ("@f", n.Fecha), ("@h", n.Horas), ("@m", n.Monto), ("@d", n.Detalle));
        }

        // --- Producción, laboratorio, lotes y calidad ---
        for (var i = 1; i <= 12; i++)
        {
            var area = (i % 3) switch { 0 => "Mina", 1 => "Planta", _ => "Chancado" };
            var turno = i % 2 == 0 ? "Noche" : "Día";
            Ejecutar(conexion, tx, """
                INSERT INTO partes_produccion (fecha, turno, area, toneladas, ley, responsable, observacion, usuario_id)
                VALUES (@f, @t, @a, @ton, @ley, 'Ana Quispe', 'Parte de producción de demostración', 7)
                """, ("@f", Fecha(-i)), ("@t", turno), ("@a", area), ("@ton", 120 + (i * 17) % 180), ("@ley", Math.Round(0.85m + (i % 7) * 0.12m, 2)));
        }

        var muestras = new (long Id, string Codigo, string Proyecto, string Tipo, int Dias, string Estado, string Responsable)[]
        {
            (1, "MUE-0001", "Sector Norte - campaña Q4", "Mina", -18, "en_analisis", "Carla Núñez"),
            (2, "MUE-0002", "Sector Norte - campaña Q4", "Mina", -16, "en_analisis", "Carla Núñez"),
            (3, "MUE-0003", "Tajo Este - voladura 12", "Mina", -14, "registrada", "Carla Núñez"),
            (4, "MUE-0004", "Planta concentradora", "Planta", -12, "en_analisis", "Fiorella Paredes"),
            (5, "MUE-0005", "Planta concentradora", "Planta", -9, "registrada", "Fiorella Paredes"),
            (6, "MUE-0006", "Lote de comercialización 118", "Concentrado", -7, "en_analisis", "Carla Núñez"),
            (7, "MUE-0007", "Cantera Sur", "Mina", -5, "registrada", "Carla Núñez"),
            (8, "MUE-0008", "Planta concentradora", "Planta", -2, "registrada", "Fiorella Paredes"),
        };
        foreach (var m in muestras)
        {
            Ejecutar(conexion, tx, """
                INSERT INTO muestras (id, codigo, proyecto, tipo, fecha, estado, responsable)
                VALUES (@id, @c, @p, @t, @f, @e, @r)
                """, ("@id", m.Id), ("@c", m.Codigo), ("@p", m.Proyecto), ("@t", m.Tipo), ("@f", Fecha(m.Dias)), ("@e", m.Estado), ("@r", m.Responsable));
            foreach (var a in new (string Elemento, decimal Ley, string Unidad)[]
            {
                ("Cobre", Math.Round(0.65m + m.Id * 0.08m, 2), "%"),
                ("Plomo", Math.Round(0.22m + m.Id * 0.03m, 2), "%"),
                ("Zinc", Math.Round(1.10m + m.Id * 0.11m, 2), "%"),
                ("Plata", Math.Round(28m + m.Id * 3.5m, 1), "g/t"),
                ("Humedad", Math.Round(4.5m + m.Id * 0.4m, 1), "%"),
            })
            {
                Ejecutar(conexion, tx, """
                    INSERT INTO analisis_laboratorio (muestra_id, elemento, ley, unidad, fecha)
                    VALUES (@m, @e, @l, @u, @f)
                    """, ("@m", m.Id), ("@e", a.Elemento), ("@l", a.Ley), ("@u", a.Unidad), ("@f", Fecha(m.Dias + 1)));
            }
        }

        var lotesNuevos = new (long Producto, long Almacen, string Codigo, decimal Cantidad, decimal Costo, int Vence)[]
        {
            (11, 1, "L-SELL-2601", 10, 92, 70), (12, 2, "L-BOMB-2602", 3, 460, 25),
            (14, 1, "L-ACE-2603", 18, 55, 120), (16, 2, "L-NEU-2604", 6, 455, 14),
            (20, 1, "L-BAT-2605", 4, 360, 22), (26, 1, "L-RESP-2606", 12, 38, 90),
            (30, 1, "L-REAC-2607", 5, 78, 180), (23, 3, "L-CASC-2608", 20, 25, 240),
        };
        foreach (var l in lotesNuevos)
        {
            Ejecutar(conexion, tx, """
                INSERT INTO lotes (producto_id, almacen_id, codigo, cantidad, costo_unitario, fecha_vencimiento, fecha_ingreso)
                VALUES (@p, @a, @c, @q, @co, @v, @f)
                """, ("@p", l.Producto), ("@a", l.Almacen), ("@c", l.Codigo), ("@q", l.Cantidad), ("@co", l.Costo),
                ("@v", Fecha(l.Vence)), ("@f", Fecha(-20)));
        }

        for (var i = 1; i <= 6; i++)
        {
            var productoId = i * 4 <= 30 ? i * 4 : 30;
            var estado = i % 4 == 0 ? "planificada" : i % 3 == 0 ? "en_proceso" : "terminada";
            var planificada = 30 + i * 15;
            var producida = estado == "terminada" ? planificada - 2 - i : 0;
            var merma = estado == "terminada" ? 2 + i : 0;
            var inicio = Mes(2, 5 + i * 3);
            var fin = estado == "terminada" ? Mes(2, 7 + i * 3) : (string?)null;
            var numero = $"OP-{i + 4:0000}";
            Ejecutar(conexion, tx, """
                INSERT INTO ordenes_produccion (numero, producto_id, cantidad_planificada, cantidad_producida, merma, estado, fecha_inicio, fecha_fin, responsable, observacion, usuario_id)
                VALUES (@num, @prod, @plan, @prod_, @merma, @est, @fi, @ff, 'Ana Quispe', 'Orden de demostración', 7)
                """, ("@num", numero), ("@prod", productoId), ("@plan", planificada), ("@prod_", producida), ("@merma", merma),
                ("@est", estado), ("@fi", inicio), ("@ff", fin));
            if (estado == "terminada")
            {
                Ejecutar(conexion, tx, """
                    INSERT INTO inspecciones_calidad (orden_id, producto_id, fecha, muestra, resultado, defectos, observacion, responsable, usuario_id)
                    VALUES ((SELECT id FROM ordenes_produccion WHERE numero = @num), @prod, @f, @muestra, @res, @def, 'Inspección de lote de demostración', 'Carla Núñez', 7)
                    """, ("@num", numero), ("@prod", productoId), ("@f", fin!), ("@muestra", $"M-{i:000}"),
                    ("@res", i % 3 == 0 ? "observado" : "aprobado"), ("@def", i % 3 == 0 ? "1 unidad fuera de tolerancia" : ""));
            }
        }

        // --- Cierres mensuales de los dos meses anteriores ---
        var periodo1 = Mes(2, 1)[..7];
        var periodo2 = Mes(3, 1)[..7];
        var resumenCierre = """
            {"ventas":{"total":48250.5,"pedidos":18},"compras":{"total":22140.0,"ordenes":5},"inventario":{"valorCosto":18950.25,"valorVenta":31280.4},"produccion":{"unidades":1240.0,"merma":38.5}}
            """;
        Ejecutar(conexion, tx, """
            INSERT OR IGNORE INTO cierres_mensuales (periodo, cerrado_en, usuario_id, usuario, resumen_json)
            VALUES (@p1, @f1, 5, 'gerencia', @r), (@p2, @f2, 5, 'gerencia', @r)
            """, ("@p1", periodo1), ("@f1", $"{periodo1}-28T18:00:00"), ("@p2", periodo2), ("@f2", $"{periodo2}-28T18:00:00"), ("@r", resumenCierre));

        // --- Documentos SUNAT simulados (el comprobante 1 queda pendiente para probar la emisión) ---
        void InsertarDocumentoSunat(long comprobanteId, string estadoSunat, string codigo, string descripcion, string fecha)
        {
            var xml = $"""<?xml version="1.0" encoding="UTF-8"?><Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2"><cbc:ID xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2">VULPEX-{comprobanteId:0000}</cbc:ID><cbc:IssueDate xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2">{fecha}</cbc:IssueDate><ds:Signature xmlns:ds="http://www.w3.org/2000/09/xmldsig#"><ds:KeyName>Vulpex-Demo-Simulado</ds:KeyName></ds:Signature></Invoice>""";
            var cdr = $"""<?xml version="1.0" encoding="UTF-8"?><ApplicationResponse><ResponseCode>{codigo}</ResponseCode><Description>{descripcion}</Description></ApplicationResponse>""";
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(xml))).ToLowerInvariant();
            var firma = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(hash[..32]));
            Ejecutar(conexion, tx, """
                INSERT OR IGNORE INTO documentos_sunat (comprobante_id, estado_sunat, codigo_respuesta, descripcion_respuesta, xml_firmado, firma_sha256, hash_cpe, cdr_xml, fecha_envio)
                VALUES (@c, @e, @co, @d, @x, @fs, @h, @cdr, @f)
                """, ("@c", comprobanteId), ("@e", estadoSunat), ("@co", codigo), ("@d", descripcion),
                ("@x", xml), ("@fs", firma), ("@h", hash), ("@cdr", cdr), ("@f", fecha + "T10:15:00"));
        }
        InsertarDocumentoSunat(2, "aceptado", "0", "El comprobante B001-00000001 ha sido aceptado (SUNAT simulada).", Mes(4, 15));
        InsertarDocumentoSunat(3, "aceptado", "0", "El comprobante F001-00000002 ha sido aceptado (SUNAT simulada).", Mes(3, 9));
        InsertarDocumentoSunat(4, "rechazado", "2017", "El documento no cumple validaciones básicas simuladas.", Mes(1, 11));
        InsertarDocumentoSunat(5, "aceptado", "0", "El comprobante B001-00000002 ha sido aceptado (SUNAT simulada).", Mes(0, Math.Max(1, ahora.Day - 1)));
        foreach (var comp in nuevosComprobantes.Where((c, idx) => idx % 2 == 0).Take(8))
        {
            if (comp.Id == 14)
                InsertarDocumentoSunat(comp.Id, "baja_aceptada", "0", "Comunicación de baja aceptada (SUNAT simulada).", comp.Fecha);
            else
                InsertarDocumentoSunat(comp.Id, "aceptado", "0", $"El comprobante ha sido aceptado (SUNAT simulada).", comp.Fecha);
        }

        // --- Auditoría de ejemplo ---
        var eventosAuditoria = new (string Accion, string Entidad, string EntidadId, string Detalle, string Usuario, long UsuarioId)[]
        {
            ("CREAR", "pedidos_venta", "10", "PV-0010", "ventas", 2),
            ("CONFIRMAR", "pedidos_venta", "10", "PV-0010", "ventas", 2),
            ("DESPACHAR", "pedidos_venta", "10", "PV-0010", "ventas", 2),
            ("FACTURAR", "comprobantes", "6", "Comprobante emitido", "ventas", 2),
            ("RECIBIR", "ordenes_compra", "5", "OC-0005", "logistica", 4),
            ("PAGO", "pagos", "3", "pago a proveedor", "logistica", 4),
            ("APROBAR", "requerimientos", "1", "REQ-0001", "gerencia", 5),
            ("CIERRE", "cierres_mensuales", periodo1, "Cierre mensual", "gerencia", 5),
            ("CREAR", "lotes", "4", "L-NEU-2604", "almacen", 3),
            ("EVENTO", "flota", "1", "combustible", "operaciones", 7),
        };
        foreach (var a in eventosAuditoria)
        {
            Ejecutar(conexion, tx, """
                INSERT INTO auditoria (fecha, usuario_id, usuario, accion, entidad, entidad_id, detalle)
                VALUES (@f, @u, @us, @a, @e, @id, @d)
                """, ("@f", ahora.AddHours(-2).ToString("s")), ("@u", a.UsuarioId), ("@us", a.Usuario), ("@a", a.Accion),
                ("@e", a.Entidad), ("@id", a.EntidadId), ("@d", a.Detalle));
        }
    }

    private const string Esquema = """
        CREATE TABLE IF NOT EXISTS usuarios (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            usuario TEXT NOT NULL UNIQUE,
            nombre TEXT NOT NULL,
            rol TEXT NOT NULL,
            password_hash TEXT NOT NULL,
            activo INTEGER NOT NULL DEFAULT 1,
            token_version INTEGER NOT NULL DEFAULT 1,
            creado_en TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS clientes (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            documento TEXT NOT NULL UNIQUE,
            nombre TEXT NOT NULL,
            contacto TEXT,
            telefono TEXT,
            email TEXT,
            direccion TEXT,
            activo INTEGER NOT NULL DEFAULT 1
        );
        CREATE TABLE IF NOT EXISTS proveedores (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            ruc TEXT NOT NULL UNIQUE,
            nombre TEXT NOT NULL,
            contacto TEXT,
            telefono TEXT,
            email TEXT,
            activo INTEGER NOT NULL DEFAULT 1
        );
        CREATE TABLE IF NOT EXISTS almacenes (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            nombre TEXT NOT NULL UNIQUE,
            ubicacion TEXT
        );
        CREATE TABLE IF NOT EXISTS productos (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            codigo TEXT NOT NULL UNIQUE,
            nombre TEXT NOT NULL,
            categoria TEXT NOT NULL,
            unidad TEXT NOT NULL,
            precio REAL NOT NULL,
            costo REAL NOT NULL,
            stock_minimo REAL NOT NULL,
            activo INTEGER NOT NULL DEFAULT 1
        );
        CREATE TABLE IF NOT EXISTS stock (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            producto_id INTEGER NOT NULL REFERENCES productos(id),
            almacen_id INTEGER NOT NULL REFERENCES almacenes(id),
            cantidad REAL NOT NULL DEFAULT 0,
            costo_promedio REAL NOT NULL DEFAULT 0,
            UNIQUE(producto_id, almacen_id)
        );
        CREATE TABLE IF NOT EXISTS movimientos_stock (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            fecha TEXT NOT NULL,
            producto_id INTEGER NOT NULL REFERENCES productos(id),
            almacen_id INTEGER NOT NULL REFERENCES almacenes(id),
            tipo TEXT NOT NULL,
            cantidad REAL NOT NULL,
            costo_unitario REAL NOT NULL DEFAULT 0,
            motivo TEXT,
            referencia TEXT,
            usuario_id INTEGER
        );
        CREATE TABLE IF NOT EXISTS pedidos_venta (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            numero TEXT NOT NULL UNIQUE,
            cliente_id INTEGER NOT NULL REFERENCES clientes(id),
            fecha TEXT NOT NULL,
            estado TEXT NOT NULL,
            moneda TEXT NOT NULL DEFAULT 'USD',
            subtotal REAL NOT NULL,
            igv REAL NOT NULL,
            total REAL NOT NULL,
            usuario_id INTEGER,
            observacion TEXT
        );
        CREATE TABLE IF NOT EXISTS pedidos_venta_lineas (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            pedido_id INTEGER NOT NULL REFERENCES pedidos_venta(id) ON DELETE CASCADE,
            producto_id INTEGER NOT NULL REFERENCES productos(id),
            cantidad REAL NOT NULL,
            precio_unitario REAL NOT NULL,
            subtotal REAL NOT NULL
        );
        CREATE TABLE IF NOT EXISTS ordenes_compra (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            numero TEXT NOT NULL UNIQUE,
            proveedor_id INTEGER NOT NULL REFERENCES proveedores(id),
            fecha TEXT NOT NULL,
            estado TEXT NOT NULL,
            moneda TEXT NOT NULL DEFAULT 'USD',
            subtotal REAL NOT NULL,
            igv REAL NOT NULL,
            total REAL NOT NULL,
            usuario_id INTEGER,
            observacion TEXT
        );
        CREATE TABLE IF NOT EXISTS ordenes_compra_lineas (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            orden_id INTEGER NOT NULL REFERENCES ordenes_compra(id) ON DELETE CASCADE,
            producto_id INTEGER NOT NULL REFERENCES productos(id),
            cantidad REAL NOT NULL,
            costo_unitario REAL NOT NULL,
            subtotal REAL NOT NULL
        );
        CREATE TABLE IF NOT EXISTS series_comprobantes (
            tipo TEXT PRIMARY KEY,
            serie TEXT NOT NULL,
            correlativo INTEGER NOT NULL DEFAULT 0
        );
        CREATE TABLE IF NOT EXISTS comprobantes (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            tipo TEXT NOT NULL,
            serie TEXT NOT NULL,
            numero INTEGER NOT NULL,
            fecha TEXT NOT NULL,
            cliente_id INTEGER NOT NULL REFERENCES clientes(id),
            pedido_id INTEGER REFERENCES pedidos_venta(id),
            subtotal REAL NOT NULL,
            igv REAL NOT NULL,
            total REAL NOT NULL,
            estado TEXT NOT NULL DEFAULT 'emitido',
            usuario_id INTEGER
        );
        CREATE TABLE IF NOT EXISTS vehiculos (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            placa TEXT NOT NULL UNIQUE,
            tipo TEXT NOT NULL,
            marca TEXT,
            modelo TEXT,
            anio INTEGER,
            estado TEXT NOT NULL DEFAULT 'operativo',
            horometro REAL NOT NULL DEFAULT 0,
            responsable TEXT,
            proximo_mantenimiento TEXT,
            documento_vence TEXT
        );
        CREATE TABLE IF NOT EXISTS mantenimientos (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            vehiculo_id INTEGER NOT NULL REFERENCES vehiculos(id),
            tipo TEXT NOT NULL,
            descripcion TEXT NOT NULL,
            fecha_inicio TEXT NOT NULL,
            fecha_fin TEXT,
            costo REAL NOT NULL DEFAULT 0,
            estado TEXT NOT NULL DEFAULT 'abierto',
            usuario_id INTEGER
        );
        CREATE TABLE IF NOT EXISTS empleados (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            documento TEXT NOT NULL UNIQUE,
            nombre TEXT NOT NULL,
            cargo TEXT NOT NULL,
            area TEXT NOT NULL,
            fecha_ingreso TEXT NOT NULL,
            activo INTEGER NOT NULL DEFAULT 1,
            sueldo REAL NOT NULL DEFAULT 0
        );
        CREATE TABLE IF NOT EXISTS asistencias (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            empleado_id INTEGER NOT NULL REFERENCES empleados(id),
            fecha TEXT NOT NULL,
            estado TEXT NOT NULL,
            horas REAL NOT NULL DEFAULT 0,
            observacion TEXT,
            UNIQUE(empleado_id, fecha)
        );
        CREATE TABLE IF NOT EXISTS partes_produccion (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            fecha TEXT NOT NULL,
            turno TEXT NOT NULL,
            area TEXT NOT NULL,
            toneladas REAL NOT NULL,
            ley REAL NOT NULL,
            responsable TEXT,
            observacion TEXT,
            usuario_id INTEGER
        );
        CREATE TABLE IF NOT EXISTS muestras (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            codigo TEXT NOT NULL UNIQUE,
            proyecto TEXT NOT NULL,
            tipo TEXT NOT NULL,
            fecha TEXT NOT NULL,
            estado TEXT NOT NULL DEFAULT 'registrada',
            responsable TEXT
        );
        CREATE TABLE IF NOT EXISTS analisis_laboratorio (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            muestra_id INTEGER NOT NULL REFERENCES muestras(id) ON DELETE CASCADE,
            elemento TEXT NOT NULL,
            ley REAL NOT NULL,
            unidad TEXT NOT NULL,
            fecha TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS tareas (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            titulo TEXT NOT NULL,
            descripcion TEXT,
            responsable_id INTEGER REFERENCES usuarios(id),
            prioridad TEXT NOT NULL DEFAULT 'media',
            estado TEXT NOT NULL DEFAULT 'pendiente',
            fecha_limite TEXT,
            creado_en TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS parametros (
            clave TEXT PRIMARY KEY,
            valor TEXT NOT NULL,
            descripcion TEXT
        );
        CREATE TABLE IF NOT EXISTS auditoria (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            fecha TEXT NOT NULL,
            usuario_id INTEGER,
            usuario TEXT,
            accion TEXT NOT NULL,
            entidad TEXT NOT NULL,
            entidad_id TEXT,
            detalle TEXT
        );
        CREATE TABLE IF NOT EXISTS secuencias (
            nombre TEXT PRIMARY KEY,
            valor INTEGER NOT NULL
        );
        CREATE TABLE IF NOT EXISTS idempotencia (
            usuario TEXT NOT NULL,
            clave TEXT NOT NULL,
            endpoint TEXT NOT NULL,
            codigo INTEGER NOT NULL,
            content_type TEXT,
            cuerpo BLOB NOT NULL,
            creada_en TEXT NOT NULL,
            PRIMARY KEY (usuario, clave)
        );
        CREATE TABLE IF NOT EXISTS pagos (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            tipo TEXT NOT NULL,
            comprobante_id INTEGER,
            orden_compra_id INTEGER,
            fecha TEXT NOT NULL,
            monto REAL NOT NULL,
            medio TEXT,
            referencia TEXT,
            nota TEXT,
            usuario_id INTEGER
        );
        CREATE TABLE IF NOT EXISTS notas_comprobante (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            comprobante_id INTEGER NOT NULL REFERENCES comprobantes(id),
            tipo TEXT NOT NULL,
            motivo TEXT NOT NULL,
            monto REAL NOT NULL,
            fecha TEXT NOT NULL,
            usuario_id INTEGER
        );
        CREATE TABLE IF NOT EXISTS requerimientos (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            numero TEXT NOT NULL UNIQUE,
            descripcion TEXT NOT NULL,
            area TEXT NOT NULL,
            monto_estimado REAL NOT NULL DEFAULT 0,
            estado TEXT NOT NULL DEFAULT 'pendiente',
            solicitante_id INTEGER NOT NULL,
            aprobador_id INTEGER,
            motivo_rechazo TEXT,
            fecha TEXT NOT NULL,
            decidido_en TEXT
        );
        CREATE TABLE IF NOT EXISTS devoluciones (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            pedido_id INTEGER NOT NULL REFERENCES pedidos_venta(id),
            producto_id INTEGER NOT NULL REFERENCES productos(id),
            cantidad REAL NOT NULL,
            motivo TEXT NOT NULL,
            monto REAL NOT NULL,
            fecha TEXT NOT NULL,
            usuario_id INTEGER
        );
        CREATE TABLE IF NOT EXISTS lotes (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            producto_id INTEGER NOT NULL REFERENCES productos(id),
            almacen_id INTEGER NOT NULL REFERENCES almacenes(id),
            codigo TEXT NOT NULL,
            cantidad REAL NOT NULL,
            costo_unitario REAL NOT NULL DEFAULT 0,
            fecha_vencimiento TEXT,
            fecha_ingreso TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS cierres_mensuales (
            periodo TEXT PRIMARY KEY,
            cerrado_en TEXT NOT NULL,
            usuario_id INTEGER,
            usuario TEXT,
            resumen_json TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS flota_eventos (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            vehiculo_id INTEGER NOT NULL REFERENCES vehiculos(id),
            tipo TEXT NOT NULL,
            fecha TEXT NOT NULL,
            detalle TEXT,
            galones REAL,
            importe REAL,
            horometro REAL,
            conforme INTEGER NOT NULL DEFAULT 1,
            usuario_id INTEGER
        );
        CREATE TABLE IF NOT EXISTS ordenes_produccion (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            numero TEXT NOT NULL UNIQUE,
            producto_id INTEGER NOT NULL REFERENCES productos(id),
            cantidad_planificada REAL NOT NULL,
            cantidad_producida REAL NOT NULL DEFAULT 0,
            merma REAL NOT NULL DEFAULT 0,
            estado TEXT NOT NULL DEFAULT 'planificada',
            fecha_inicio TEXT NOT NULL,
            fecha_fin TEXT,
            responsable TEXT,
            observacion TEXT,
            usuario_id INTEGER
        );
        CREATE TABLE IF NOT EXISTS inspecciones_calidad (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            orden_id INTEGER REFERENCES ordenes_produccion(id),
            producto_id INTEGER NOT NULL REFERENCES productos(id),
            fecha TEXT NOT NULL,
            muestra TEXT,
            resultado TEXT NOT NULL DEFAULT 'aprobado',
            defectos TEXT,
            observacion TEXT,
            responsable TEXT,
            usuario_id INTEGER
        );
        CREATE TABLE IF NOT EXISTS documentos_sunat (
            comprobante_id INTEGER PRIMARY KEY REFERENCES comprobantes(id),
            estado_sunat TEXT NOT NULL,
            codigo_respuesta TEXT,
            descripcion_respuesta TEXT,
            xml_firmado TEXT NOT NULL,
            firma_sha256 TEXT NOT NULL,
            hash_cpe TEXT NOT NULL,
            cdr_xml TEXT,
            fecha_envio TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS novedades_rrhh (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            empleado_id INTEGER NOT NULL REFERENCES empleados(id),
            tipo TEXT NOT NULL,
            fecha TEXT NOT NULL,
            horas REAL,
            monto REAL NOT NULL DEFAULT 0,
            detalle TEXT,
            usuario_id INTEGER
        );
        CREATE INDEX IF NOT EXISTS idx_pedidos_estado_fecha ON pedidos_venta(estado, fecha);
        CREATE INDEX IF NOT EXISTS idx_pagos_comprobante ON pagos(comprobante_id);
        CREATE INDEX IF NOT EXISTS idx_pagos_orden ON pagos(orden_compra_id);
        CREATE INDEX IF NOT EXISTS idx_notas_comprobante ON notas_comprobante(comprobante_id);
        CREATE INDEX IF NOT EXISTS idx_lotes_producto ON lotes(producto_id, almacen_id);
        CREATE INDEX IF NOT EXISTS idx_flota_eventos_vehiculo ON flota_eventos(vehiculo_id, fecha);
        CREATE INDEX IF NOT EXISTS idx_novedades_empleado ON novedades_rrhh(empleado_id, fecha);
        CREATE INDEX IF NOT EXISTS idx_comprobantes_pedido ON comprobantes(pedido_id);
        CREATE INDEX IF NOT EXISTS idx_movimientos_producto_almacen ON movimientos_stock(producto_id, almacen_id);
        CREATE INDEX IF NOT EXISTS idx_auditoria_entidad ON auditoria(entidad, id);
        CREATE INDEX IF NOT EXISTS idx_asistencias_fecha ON asistencias(fecha);
        """;
}
