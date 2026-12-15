# Nexo ERP · gestión integral

ERP de demostración full-stack construido con **Angular 22**, **.NET 10 minimal API** y **SQLite**, con autenticación JWT, roles y permisos, operaciones transaccionales de ventas/compras/inventario, facturación interna, flota, RRHH, producción, laboratorio, tareas, reportes, exportación CSV, auditoría y dashboard ejecutivo.

Proyecto de portafolio: marca genérica, datos ficticios y creado desde cero, sin información ni servicios de terceros.

![Dashboard ejecutivo](docs/captura-dashboard.png)

![Pedido de venta con flujo de aprobación y despacho](docs/captura-comercial.png)

![Arquitectura](docs/arquitectura.svg)

## Módulos

| Módulo | Qué incluye |
|---|---|
| **Dashboard** | KPIs de ventas, facturación, producción, pedidos, compras, stock crítico, flota y asistencia; gráfico de ventas de 6 meses; alertas operativas; stock crítico y últimos movimientos. |
| **Comercial** | Clientes (CRUD) y pedidos de venta con líneas, subtotal/IGV/total, flujo `borrador → confirmado → despachado` o `anulado`; el despacho descuenta stock y registra kardex en una transacción. |
| **Logística y compras** | Proveedores (CRUD) y órdenes de compra `pendiente → recibida / anulada`; la recepción incrementa stock y registra el movimiento. |
| **Almacén e inventario** | Stock por almacén con alerta de mínimo, kardex, movimientos `entrada / salida / ajuste`, transferencias entre almacenes y catálogo de productos. |
| **Facturación** | Comprobantes internos (factura/boleta), series y correlativos, emisión desde pedidos despachados y anulación. |
| **Flota y mantenimiento** | Vehículos, horómetros, vencimiento de documentos, órdenes de mantenimiento que cambian el estado del vehículo entre `operativo` y `en_taller`. |
| **RRHH y asistencia** | Empleados (CRUD) y registro diario de asistencia con upsert por empleado/fecha. |
| **Producción** | Partes diarios por turno y planta con toneladas, ley, responsables y acumulados. |
| **Laboratorio y geología** | Muestras con código automático, estados y análisis de leyes por elemento. |
| **Tareas** | Tablero de tareas con prioridad, responsable, fecha límite y cambios rápidos de estado. |
| **Reportes** | Valorización de inventario, ventas por cliente, asistencia del mes, producción por área y exportación CSV autenticada. |
| **Administración** | Usuarios y roles, parámetros generales y auditoría de operaciones. |

## Roles y cuentas de demostración

La contraseña se almacena con **PBKDF2-SHA256** (100.000 iteraciones, sal aleatoria). El login devuelve un JWT HMAC-SHA256 de 8 horas y cada endpoint aplica políticas por rol.

| Rol | Usuario | Contraseña | Puede |
|---|---|---|---|
| ADMINISTRADOR | `admin` | `admin123` | Todo, usuarios, parámetros y auditoría |
| VENTAS | `ventas` | `ventas123` | Clientes, pedidos, despachos y facturación |
| ALMACEN | `almacen` | `almacen123` | Stock, movimientos, productos, recepción y despacho |
| LOGISTICA | `logistica` | `logistica123` | Proveedores, órdenes de compra y recepción |
| GERENCIA | `gerencia` | `gerencia123` | Consulta ejecutiva y reportes |
| RRHH | `rrhh` | `rrhh123` | Empleados y asistencia |
| OPERACIONES | `operaciones` | `operaciones123` | Flota, mantenimiento, producción, laboratorio y tareas |

El menú lateral del frontend se filtra por rol y el backend vuelve a validar cada operación con `RequireAuthorization("...")`.

## Cómo correrlo

Requisitos: .NET SDK 10, Node.js 20+ (probado con Node 24).

### Backend

```bash
cd backend
dotnet run --project src/NexoErp.Api --urls http://127.0.0.1:5090
```

La base SQLite se crea y siembra automáticamente en `backend/src/NexoErp.Api/data/nexo-erp.db`. Para reiniciar los datos de demostración, detén la API, borra ese archivo y vuelve a iniciar.

### Frontend en desarrollo

En otra terminal:

```bash
cd frontend
npm install
npm start
```

Abre `http://localhost:4200`. El proxy de Angular reenvía `/api` al backend en `127.0.0.1:5090`.

### Una sola URL

El build de Angular se emite dentro del backend:

```bash
cd frontend
npm run build
cd ../backend
dotnet run --project src/NexoErp.Api --urls http://127.0.0.1:5090
```

Luego abre `http://127.0.0.1:5090`. La API expone `GET /api/salud` con el estado, la versión de esquema aplicada y cantidad de tablas.

### Endurecimiento del núcleo (Fase 1)

- **Concurrencia de stock**: las transacciones de escritura son `IMMEDIATE` y las salidas usan `UPDATE ... WHERE cantidad >= @cantidad`; las entradas usan `ON CONFLICT ... DO UPDATE SET cantidad = stock.cantidad + excluded.cantidad`. Dos despachos simultáneos no pueden dejar stock negativo.
- **Secuencias atómicas**: pedidos (`PV-`), órdenes de compra (`OC-`), muestras (`MUE-`) y comprobantes (`F001`/`B001`) usan tablas de secuencia con `UPDATE ... RETURNING`, no `MAX(id)+1`.
- **Auditoría transaccional**: ventas, compras, inventario y facturación escriben su evento de auditoría dentro de la misma transacción; si la operación falla no queda rastro y si confirma queda todo junto.
- **Idempotencia**: cualquier `POST`/`PUT`/`PATCH`/`DELETE` autenticado puede enviar el header `Idempotency-Key` (máx. 100 caracteres). La misma clave + usuario + endpoint devuelve la respuesta original; usarla en otro endpoint responde `409 idempotency-conflict`.
- **JWT endurecido**: el token incluye versión (`tv`) y en cada request se valida contra el usuario activo; desactivar, cambiar rol o cambiar contraseña revoca los tokens vigentes. En producción se rechaza el secreto de demo y se exige `Jwt:Secret`/`JWT_SECRET` de 32+ caracteres.
- **Rate limiting de login**: 5 intentos fallidos por usuario+IP en 5 minutos bloquean temporalmente con `429 demasiados-intentos`.
- **Migraciones y compatibilidad**: tabla `migraciones`, migración idempotente de columnas nuevas y backfill de secuencias; funciona sobre bases existentes de la demo.
- **Paginación**: listados principales aceptan `limite` (1–500) y `desplazamiento`.
- **Redondeo monetario**: montos, precios, costos y sueldos se redondean a 2 decimales con `MidpointRounding.AwayFromZero` y los agregados SQL usan `ROUND(..., 2)`.
- **Seguridad HTTP**: cabeceras `X-Content-Type-Options`, `X-Frame-Options`, `Referrer-Policy` y `Content-Security-Policy`; contraseñas nuevas de mínimo 8 caracteres.
- **Frontend**: `roleGuard` en rutas además del filtrado del menú, para que una URL directa a un módulo sin permiso redirija al dashboard.

### Pruebas

```bash
cd backend
dotnet test NexoErp.slnx
```

22 pruebas de integración y unidad que cubren: hash de contraseñas, login/JWT/roles, revocación de tokens, bloqueo por intentos fallidos, idempotencia, dashboard y reportes/CSV, flujo completo de venta → despacho → facturación → anulación, stock insuficiente sin efectos parciales, despachos concurrentes sin sobreventa, numeración concurrente única, auditoría transaccional, compra → recepción, movimientos/transferencias/ajustes de stock, mantenimiento, producción, laboratorio, tareas, RRHH, administración, paginación, redondeo monetario y catálogos.

## Arquitectura

```
backend/
  NexoErp.slnx
  src/NexoErp.Api/
    Program.cs                  DI, JWT, políticas, CORS, manejo de errores
    Data/ErpDatabase.cs         Esquema SQLite, semilla ficticia, helpers
    Models/ErpModels.cs         DTOs de entrada y salida
    Security/                   PBKDF2, JWT, excepciones de dominio
    Services/
      AuthService.cs            Login, usuarios, parámetros
      CatalogosService.cs       Clientes, proveedores, productos, almacenes
      InventarioService.cs      Stock, kardex, movimientos, transferencias
      VentasService.cs          Pedidos, despacho y comprobantes
      ComprasService.cs         Órdenes de compra y recepción
      OperacionesService.cs     Flota, producción, laboratorio y tareas
      RrhhService.cs            Empleados y asistencia
      ReportesService.cs        Dashboard, reportes y CSV
      AuditoriaService.cs       Registro transversal de operaciones
    Endpoints/ErpEndpoints.cs   Mapa de rutas HTTP y autorización
  tests/NexoErp.Tests/          xUnit + WebApplicationFactory (14 pruebas)
frontend/
  src/app/
    core/                       Servicio HTTP, interceptor JWT, guard, modelos, formato
    layout/shell.component.ts   Menú lateral filtrado por rol y topbar
    pages/                      Login, dashboard y 11 módulos operativos
  proxy.conf.json               Proxy /api → backend en desarrollo
docs/                           Capturas y diagrama de arquitectura
```

### Reglas de negocio destacadas

- **Ventas**: solo un pedido en borrador se confirma; solo uno confirmado se despacha; el despacho valida stock de todas las líneas antes de confirmar la transacción y registra una salida por línea. Si falta stock, responde `409 stock-insuficiente` sin modificar stock ni estado.
- **Facturación**: solo se factura un pedido despachado sin comprobante emitido; el correlativo se incrementa dentro de la misma transacción por tipo (`F001`, `B001`). Un comprobante emitido se puede anular una vez.
- **Compras**: al recibir una orden pendiente se genera una entrada de stock por línea y se marca como recibida; no se puede recibir ni anular dos veces.
- **Inventario**: salidas y ajustes validan stock no negativo; las transferencias generan salida y entrada con la misma referencia; todo movimiento queda en el kardex con usuario y motivo.
- **Flota**: abrir un mantenimiento bloquea un segundo mantenimiento abierto para el mismo vehículo y pasa el vehículo a `en_taller`; cerrarlo lo devuelve a `operativo` y reprograma el próximo mantenimiento.
- **Auditoría**: login, creaciones, actualizaciones, confirmaciones, despachos, recepciones, movimientos, facturación, mantenimiento y tareas dejan registro con usuario, acción, entidad y detalle.

## API principal

| Grupo | Rutas |
|---|---|
| Auth/Admin | `POST /api/auth/login`, `GET /api/auth/perfil`, `/api/usuarios`, `/api/parametros`, `/api/auditoria` |
| Catálogos | `/api/clientes`, `/api/proveedores`, `/api/productos`, `/api/almacenes` |
| Inventario | `GET /api/stock`, `GET/POST /api/stock/movimientos`, `POST /api/stock/transferir` |
| Ventas | `/api/pedidos-venta`, `POST /api/pedidos-venta/{id}/confirmar`, `/despachar`, `/anular` |
| Facturación | `/api/comprobantes`, `POST /api/comprobantes/desde-pedido/{id}`, `/api/comprobantes/{id}/anular`, `/api/series` |
| Compras | `/api/ordenes-compra`, `POST /api/ordenes-compra/{id}/recibir`, `/anular` |
| Operaciones | `/api/vehiculos`, `/api/mantenimientos`, `/api/partes-produccion`, `/api/muestras`, `/api/tareas` |
| RRHH | `/api/empleados`, `/api/asistencias` |
| Analítica | `GET /api/dashboard`, `GET /api/reportes`, `GET /api/reportes/export?tipo=inventario\|ventas\|comprobantes` |

Todos los endpoints responden JSON en `camelCase`; los errores de negocio usan `{ "error": "codigo", "mensaje": "..." }` con códigos HTTP 400/401/403/404/409.

## Alcance y notas de seguridad

- **Demo local**: el secreto JWT de demostración solo se acepta en entorno `Development`; en producción configura `Jwt:Secret` o `JWT_SECRET` (32+ caracteres).
- **Facturación interna**: no hay integración con SUNAT, firma digital, PDF ni envío de comprobantes; es un flujo de demostración.
- **SQLite**: adecuado para la demo y pruebas de integración; para producción se migraría a SQL Server/PostgreSQL con migraciones versionadas.
- **Pendiente de fases siguientes**: CxC/CxP y pagos, caja/bancos, notas de crédito/débito, requerimientos/cotizaciones con aprobaciones, multi-moneda, lotes/vencimientos/costo promedio, cierre mensual, PDF/Excel, Docker/CI/OpenAPI, y pruebas E2E del frontend.
- Los datos personales, clientes, proveedores y documentos son ficticios.

## Licencia

MIT. Ver [LICENSE](LICENSE).
