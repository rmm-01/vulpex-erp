# Vulpex ERP · gestión integral

ERP de demostración full-stack construido con **Angular 22**, **.NET 10 minimal API** y **SQLite**, con autenticación JWT, roles y permisos, operaciones transaccionales de ventas/compras/inventario, facturación interna con SUNAT simulada, manufactura, calidad, flota, RRHH con planilla base, tareas, reportes, exportación CSV/Excel/PDF, auditoría y dashboard ejecutivo.

Proyecto de portafolio: marca genérica, datos ficticios y creado desde cero, sin información ni servicios de terceros.

[![CI](https://github.com/rmm-01/vulpex-erp/actions/workflows/ci.yml/badge.svg)](https://github.com/rmm-01/vulpex-erp/actions/workflows/ci.yml)
[![Demo Docker](https://github.com/rmm-01/vulpex-erp/actions/workflows/publish-demo.yml/badge.svg)](https://github.com/rmm-01/vulpex-erp/actions/workflows/publish-demo.yml)

## Probar ahora

| Opción | Cómo |
|---|---|
| **Windows** | Descarga [`VulpexERP-Demo-win-x64.zip`](https://github.com/rmm-01/vulpex-erp/releases/latest), descomprime, ejecuta `iniciar-demo.cmd` y abre `http://127.0.0.1:5090`. No requiere instalar .NET ni Node. |
| **Codespaces** | [![Open in GitHub Codespaces](https://github.com/codespaces/badge.svg)](https://codespaces.new/rmm-01/vulpex-erp) |
| **Docker / GHCR** | `docker run --rm -p 5090:5090 -e JWT_SECRET="una-clave-de-al-menos-32-caracteres" ghcr.io/rmm-01/vulpex-erp:demo` |

Usuario demo principal: `admin / admin123` (más roles abajo). Todos los datos son ficticios y se restablecen con **Reiniciar demo**.

![Recorrido por Vulpex ERP: Dashboard, Comercial, Finanzas, Manufactura y SUNAT simulada](docs/demo.gif)

![Arquitectura](docs/arquitectura.svg)

## Capturas

| Dashboard | Comercial | Logística y requerimientos |
|---|---|---|
| ![Dashboard](docs/capturas/captura-dashboard.png) | ![Comercial](docs/capturas/captura-comercial.png) | ![Logística](docs/capturas/captura-logistica.png) |
| **Almacén y lotes** | **Facturación simulada** | **Finanzas** |
| ![Almacén](docs/capturas/captura-almacen.png) | ![Facturación](docs/capturas/captura-facturacion.png) | ![Finanzas](docs/capturas/captura-finanzas.png) |
| **Flota y eventos** | **RRHH, novedades y planilla** | **Reportes y cierres** |
| ![Flota](docs/capturas/captura-transporte.png) | ![RRHH](docs/capturas/captura-rrhh.png) | ![Reportes](docs/capturas/captura-reportes.png) |

## Módulos

| Módulo | Qué incluye |
|---|---|
| **Dashboard** | KPIs de ventas, facturación, producción, pedidos, compras, stock crítico, flota y asistencia; gráfico de ventas de 6 meses; alertas operativas; stock crítico y últimos movimientos. |
| **Comercial** | Clientes (CRUD), pedidos de venta con líneas, subtotal/IGV/total, flujo `borrador → confirmado → despachado` o `anulado`, devoluciones parciales con reingreso de stock y nota de crédito automática; el despacho descuenta stock y registra kardex en una transacción. |
| **Logística y compras** | Proveedores (CRUD), órdenes de compra `pendiente → recibida / anulada` y requerimientos con aprobación/rechazo por Gerencia y segregación de funciones. |
| **Almacén e inventario** | Stock por almacén con alerta de mínimo, **costo promedio ponderado** y valorización, kardex, movimientos `entrada / salida / ajuste`, transferencias entre almacenes, catálogo de productos y lotes con control de vencimientos. |
| **Facturación** | Comprobantes internos (factura/boleta) con PDF de demostración, series y correlativos, emisión desde pedidos despachados, anulación y estado SUNAT simulado (aceptado, rechazado, baja). |
| **Flota y mantenimiento** | Vehículos, horómetros, vencimiento de documentos, órdenes de mantenimiento que cambian el estado del vehículo entre `operativo` y `en_taller`, y eventos de checklist, combustible y horómetro. |
| **RRHH y asistencia** | Empleados (CRUD), asistencia diaria con upsert por empleado/fecha, novedades (horas extra, vacaciones, adelantos, contratos, exámenes médicos) y planilla base mensual. |
| **Manufactura y calidad** | Órdenes de producción `planificada → en_proceso → terminada` con cantidades, merma y eficiencia; inspecciones de calidad con resultado aprobado/observado/rechazado. |
| **Tareas** | Tablero de tareas con prioridad, responsable, fecha límite y cambios rápidos de estado. |
| **Reportes** | Valorización de inventario a costo promedio ponderado, ventas por cliente, asistencia del mes, producción por área, cierres mensuales y exportación autenticada CSV/Excel/PDF. |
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
| OPERACIONES | `operaciones` | `operaciones123` | Flota, mantenimiento, manufactura, calidad y tareas |

El menú lateral del frontend se filtra por rol y el backend vuelve a validar cada operación con `RequireAuthorization("...")`.

## Cómo correrlo

[![Open in GitHub Codespaces](https://github.com/codespaces/badge.svg)](https://codespaces.new/rmm-01/vulpex-erp)

### Descargar demo (Windows)

[Última release](https://github.com/rmm-01/vulpex-erp/releases/latest)

- **`VulpexERP-Demo-win-x64.zip`**: backend .NET 10 self-contained + frontend Angular + SQLite ya compilados. Descomprime, ejecuta `iniciar-demo.cmd` y abre `http://127.0.0.1:5090`. No requiere instalar .NET ni Node.
- Incluye `LEEME-DEMO.txt`, credenciales de los roles de demostración, datos ficticios de 6 meses y **Reiniciar demo** para admin.

### Docker / GHCR

```bash
docker run --rm -p 5090:5090 -e JWT_SECRET="una-clave-de-al-menos-32-caracteres" ghcr.io/rmm-01/vulpex-erp:demo
```

O con `docker-compose` define `JWT_SECRET` y ejecuta `docker compose up --build`. La imagen se publica automáticamente en GHCR al crear un tag `v*` o manualmente desde GitHub Actions.

### Local

Requisitos: .NET SDK 10, Node.js 20+ (probado con Node 24).

### Backend

```bash
cd backend
dotnet run --project src/VulpexErp.Api --urls http://127.0.0.1:5090
```

La base SQLite se crea y siembra automáticamente en `backend/src/VulpexErp.Api/data/vulpex-erp.db` con 6 meses de operación ficticia: clientes, proveedores, productos, pedidos, comprobantes con pagos y notas, compras, requerimientos, devoluciones, flota, RRHH, lotes, manufactura, calidad, laboratorio y cierres. Para reiniciar los datos de demostración, entra como `admin` y usa **Reiniciar demo** en la barra superior (o `POST /api/demo/reiniciar`); también puedes borrar el archivo SQLite y reiniciar la API.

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
dotnet run --project src/VulpexErp.Api --urls http://127.0.0.1:5090
```

Luego abre `http://127.0.0.1:5090`. La API expone `GET /api/salud` con el estado, la versión de esquema aplicada y cantidad de tablas.

### Fases 2 a 4 (ampliación funcional y plataforma)

- **Finanzas y cobranzas** (`/api/finanzas/*` y pantalla Finanzas): cuentas por cobrar de comprobantes emitidos, cuentas por pagar de órdenes recibidas, pagos/cobros parciales con validación de saldo, resumen de flujo neto, movimientos de caja y notas de crédito/débito con tope por saldo.
- **Requerimientos de compra con aprobación**: `REQ-0001` con secuencia atómica, estados pendiente/aprobado/rechazado y **segregación de funciones** (quien solicita no puede aprobar su propio requerimiento; solo Administrador/Gerencia aprueban).
- **Devoluciones de ventas**: devolución parcial/total de líneas de pedidos despachados, reingreso transaccional al stock, registro de devolución y nota de crédito automática si el pedido tiene comprobante emitido.
- **Inventario avanzado**: lotes con vencimiento y alertas `porVencer`, **costo promedio ponderado por almacén** (compras, ajustes y transferencias recalculan el promedio; despachos y salidas usan ese costo) y **cierre mensual** con snapshot de ventas, compras, inventario valorizado y producción; impide doble cierre del mismo periodo.
- **Flota ampliada**: eventos de checklist, combustible (galones/importe) y horómetro; actualiza automáticamente el horómetro del vehículo.
- **RRHH ampliado**: novedades de horas extras, vacaciones, adelantos, contratos y exámenes médicos; **planilla base mensual** con neto por empleado (`sueldo + extras - adelantos`).
- **Plataforma**: OpenAPI en `/openapi/v1.json`, `Dockerfile` multi-stage con Angular + API en un solo contenedor, `docker-compose.yml` con volumen persistente y `JWT_SECRET` obligatorio, y workflow de CI (GitHub Actions) para tests .NET y build Angular.
- **Frontend**: nueva pantalla Finanzas con rutas protegidas por rol, además de las pantallas existentes.

### Endurecimiento del núcleo (Fase 1)

- **Concurrencia de stock**: las transacciones de escritura son `IMMEDIATE` y las salidas usan `UPDATE ... WHERE cantidad >= @cantidad`; las entradas usan `ON CONFLICT ... DO UPDATE SET cantidad = stock.cantidad + excluded.cantidad`. Dos despachos simultáneos no pueden dejar stock negativo.
- **Secuencias atómicas**: pedidos (`PV-`), órdenes de compra (`OC-`), órdenes de producción (`OP-`), requerimientos (`REQ-`) y comprobantes (`F001`/`B001`) usan tablas de secuencia con `UPDATE ... RETURNING`, no `MAX(id)+1`.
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
dotnet test VulpexErp.slnx
```

31 pruebas de integración y unidad que cubren: hash de contraseñas, login/JWT/roles, revocación de tokens, bloqueo por intentos fallidos, idempotencia, dashboard y reportes/CSV, flujo completo de venta → despacho → facturación → anulación, stock insuficiente sin efectos parciales, despachos concurrentes sin sobreventa, numeración concurrente única, auditoría transaccional, compra → recepción, movimientos/transferencias/ajustes de stock, **valorización por costo promedio ponderado**, finanzas (CxC/CxP, pagos parciales, notas), requerimientos con segregación, devoluciones, lotes/vencimientos, cierre mensual, flota, RRHH/planilla, mantenimiento, manufactura, calidad, SUNAT simulada, tareas, administración, paginación, redondeo monetario y catálogos.

## Arquitectura

```
backend/
  VulpexErp.slnx
  src/VulpexErp.Api/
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
      OperacionesService.cs     Flota, mantenimiento y tareas
      ManufacturaService.cs     Órdenes de producción e inspecciones de calidad
      SunatService.cs           XML UBL, firma RSA-SHA256 simulada y CDR
      RrhhService.cs            Empleados y asistencia
      ReportesService.cs        Dashboard, reportes y CSV
      AuditoriaService.cs       Registro transversal de operaciones
    Endpoints/ErpEndpoints.cs   Mapa de rutas HTTP y autorización
  tests/VulpexErp.Tests/          xUnit + WebApplicationFactory (31 pruebas)
frontend/
  src/app/
    core/                       Servicio HTTP, interceptor JWT, guard, modelos, formato
    layout/shell.component.ts   Menú lateral filtrado por rol y topbar
    pages/                      Login, dashboard y 11 módulos operativos
  proxy.conf.json               Proxy /api → backend en desarrollo
docs/                           Capturas, GIF y diagrama de arquitectura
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
| Manufactura | `/api/manufactura/ordenes`, `/iniciar`, `/terminar`, `/api/calidad/inspecciones` |
| SUNAT simulada | `/api/sunat/estado`, `/api/sunat/comprobantes`, `/api/sunat/comprobantes/{id}/emitir`, `/xml`, `/baja` |
| Flota/RRHH | `/api/vehiculos`, `/api/mantenimientos`, `/api/flota/eventos`, `/api/rrhh/novedades`, `/api/rrhh/planilla`, `/api/tareas` |
| RRHH | `/api/empleados`, `/api/asistencias` |
| Analítica | `GET /api/dashboard`, `GET /api/reportes`, `GET /api/reportes/export?tipo=inventario\|ventas\|comprobantes&formato=csv\|excel\|pdf`, `GET /api/comprobantes/{id}/pdf`, `POST /api/demo/reiniciar` (solo Admin) |

Todos los endpoints responden JSON en `camelCase`; los errores de negocio usan `{ "error": "codigo", "mensaje": "..." }` con códigos HTTP 400/401/403/404/409.

## Alcance y notas de seguridad

- **Demo local**: el secreto JWT de demostración solo se acepta en entorno `Development`; en producción configura `Jwt:Secret` o `JWT_SECRET` (32+ caracteres).
- **Facturación interna**: no hay integración con SUNAT, firma digital, PDF ni envío de comprobantes; es un flujo de demostración.
- **SQLite**: adecuado para la demo y pruebas de integración; para producción se migraría a SQL Server/PostgreSQL con migraciones versionadas.
- **SUNAT simulada (no real)**: el módulo arma un XML tipo UBL 2.1, calcula digest SHA-256, firma con XMLDSig-like RSA-SHA256 (clave generada en memoria) y genera un CDR simulado con aceptado/rechazado/baja. No usa certificado digital real, no conecta con SUNAT ni tiene validez tributaria.
- **Pendiente de mayor profundidad**: adjuntos y firma digital real, multi-moneda con tipo de cambio, valorización PEPS/capas por lote (hoy costo promedio ponderado por almacén), inventario cíclico formal, planilla completa con leyes sociales, y pruebas E2E del frontend. La planilla, los cierres y los requerimientos son flujos base funcionales, no módulos contables/legales completos.
- Los datos personales, clientes, proveedores y documentos son ficticios.

## Licencia

MIT. Ver [LICENSE](LICENSE).
