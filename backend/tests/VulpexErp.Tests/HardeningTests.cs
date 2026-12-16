using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace VulpexErp.Tests;

public sealed class HardeningTests : IDisposable
{
    private readonly string _carpeta;
    private readonly WebApplicationFactory<Program> _fabrica;
    private readonly HttpClient _anonimo;

    public HardeningTests()
    {
        _carpeta = Path.Combine(Path.GetTempPath(), "vulpex-erp-hardening-" + Guid.NewGuid().ToString("N"));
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

    private async Task<HttpClient> ComoAsync(string usuario, string password, string clave = "")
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
    public async Task SaludExponeEsquemaYCabecerasDeSeguridad()
    {
        var respuesta = await _anonimo.GetAsync("/api/salud");
        Assert.Equal(HttpStatusCode.OK, respuesta.StatusCode);
        var cuerpo = await LeerAsync(respuesta);
        Assert.True(cuerpo.GetProperty("ok").GetBoolean());
        Assert.StartsWith("003_", cuerpo.GetProperty("esquema").GetString());
        Assert.Equal("nosniff", respuesta.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", respuesta.Headers.GetValues("X-Frame-Options").Single());
        Assert.Contains("default-src 'self'", respuesta.Headers.GetValues("Content-Security-Policy").Single());
    }

    [Fact]
    public async Task DespachosConcurrentesNoSobregiranStock()
    {
        var ventas = await ComoAsync("ventas", "ventas123");
        var stockInicial = (await LeerAsync(await ventas.GetAsync("/api/stock?almacenId=1&q=REP-002"))).EnumerateArray().First().GetProperty("cantidad").GetDecimal();
        Assert.Equal(8m, stockInicial);

        var ids = new List<long>();
        for (var i = 0; i < 2; i++)
        {
            var pedido = await LeerAsync(await ventas.PostAsJsonAsync("/api/pedidos-venta", new
            {
                clienteId = 1,
                lineas = new[] { new { productoId = 2, cantidad = 5m } },
            }));
            var id = pedido.GetProperty("id").GetInt64();
            await ventas.PostAsync($"/api/pedidos-venta/{id}/confirmar", null);
            ids.Add(id);
        }

        var tareas = ids.Select(id => ventas.PostAsJsonAsync($"/api/pedidos-venta/{id}/despachar", new { almacenId = 1 })).ToArray();
        var respuestas = await Task.WhenAll(tareas);

        Assert.Equal(1, respuestas.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(1, respuestas.Count(r => r.StatusCode == HttpStatusCode.Conflict));

        var stockFinal = (await LeerAsync(await ventas.GetAsync("/api/stock?almacenId=1&q=REP-002"))).EnumerateArray().First().GetProperty("cantidad").GetDecimal();
        Assert.Equal(3m, stockFinal);

        var estados = new List<string>();
        foreach (var id in ids)
        {
            var detalle = await LeerAsync(await ventas.GetAsync($"/api/pedidos-venta/{id}"));
            estados.Add(detalle.GetProperty("estado").GetString()!);
        }
        Assert.Single(estados, e => e == "despachado");
        Assert.Single(estados, e => e == "confirmado");
    }

    [Fact]
    public async Task NumeracionConcurrenteDePedidosEsUnica()
    {
        var ventas = await ComoAsync("ventas", "ventas123");
        var tareas = Enumerable.Range(0, 4).Select(_ => ventas.PostAsJsonAsync("/api/pedidos-venta", new
        {
            clienteId = 1,
            lineas = new[] { new { productoId = 1, cantidad = 1m } },
        })).ToArray();
        var respuestas = await Task.WhenAll(tareas);
        Assert.All(respuestas, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        var numeros = new List<string>();
        foreach (var respuesta in respuestas)
        {
            numeros.Add((await LeerAsync(respuesta)).GetProperty("numero").GetString()!);
        }
        Assert.Equal(4, numeros.Distinct().Count());
        Assert.All(numeros, n => Assert.StartsWith("PV-", n));
    }

    [Fact]
    public async Task IdempotenciaDevuelveLaMismaRespuestaYDetectaConflicto()
    {
        var ventas = await ComoAsync("ventas", "ventas123");
        var antes = (await LeerAsync(await ventas.GetAsync("/api/pedidos-venta?limite=500"))).GetArrayLength();

        async Task<HttpResponseMessage> EnviarPedidoAsync(string clave)
        {
            var mensaje = new HttpRequestMessage(HttpMethod.Post, "/api/pedidos-venta");
            mensaje.Headers.Add("Idempotency-Key", clave);
            mensaje.Content = JsonContent.Create(new { clienteId = 2, lineas = new[] { new { productoId = 1, cantidad = 2m } } });
            return await ventas.SendAsync(mensaje);
        }

        var primera = await EnviarPedidoAsync("clave-pedido-001");
        var segunda = await EnviarPedidoAsync("clave-pedido-001");
        Assert.Equal(HttpStatusCode.OK, primera.StatusCode);
        Assert.Equal(HttpStatusCode.OK, segunda.StatusCode);
        var idPrimera = (await LeerAsync(primera)).GetProperty("id").GetInt64();
        var idSegunda = (await LeerAsync(segunda)).GetProperty("id").GetInt64();
        Assert.Equal(idPrimera, idSegunda);

        var despues = (await LeerAsync(await ventas.GetAsync("/api/pedidos-venta?limite=500"))).GetArrayLength();
        Assert.Equal(antes + 1, despues);

        var conflicto = new HttpRequestMessage(HttpMethod.Post, "/api/clientes");
        conflicto.Headers.Add("Idempotency-Key", "clave-pedido-001");
        conflicto.Content = JsonContent.Create(new { documento = "20990000001", nombre = "Cliente conflicto" });
        var respuestaConflicto = await ventas.SendAsync(conflicto);
        Assert.Equal(HttpStatusCode.Conflict, respuestaConflicto.StatusCode);
        Assert.Equal("idempotency-conflict", (await LeerAsync(respuestaConflicto)).GetProperty("error").GetString());
    }

    [Fact]
    public async Task JwtSeRevocaAlDesactivarUsuarioOCambiarPassword()
    {
        var admin = await ComoAsync("admin", "admin123");
        var nuevo = await LeerAsync(await admin.PostAsJsonAsync("/api/usuarios", new
        {
            usuario = "temporal", nombre = "Usuario Temporal", rol = "VENTAS", password = "temporal123",
        }));
        var id = nuevo.GetProperty("id").GetInt64();
        var temporal = await ComoAsync("temporal", "temporal123");
        Assert.Equal(HttpStatusCode.OK, (await temporal.GetAsync("/api/clientes")).StatusCode);

        var desactivar = await admin.PutAsJsonAsync($"/api/usuarios/{id}", new { nombre = "Usuario Temporal", rol = "VENTAS", activo = false });
        Assert.Equal(HttpStatusCode.OK, desactivar.StatusCode);
        var conTokenViejo = await temporal.GetAsync("/api/clientes");
        Assert.Equal(HttpStatusCode.Unauthorized, conTokenViejo.StatusCode);

        await admin.PutAsJsonAsync($"/api/usuarios/{id}", new { nombre = "Usuario Temporal", rol = "VENTAS", activo = true });
        var reactivado = await ComoAsync("temporal", "temporal123");
        Assert.Equal(HttpStatusCode.OK, (await reactivado.GetAsync("/api/clientes")).StatusCode);
        var cambioPassword = await admin.PutAsJsonAsync($"/api/usuarios/{id}", new { nombre = "Usuario Temporal", rol = "VENTAS", activo = true, password = "nuevaClave123" });
        Assert.Equal(HttpStatusCode.OK, cambioPassword.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await reactivado.GetAsync("/api/clientes")).StatusCode);
    }

    [Fact]
    public async Task LoginBloqueaTrasCincoIntentosFallidos()
    {
        for (var i = 0; i < 5; i++)
        {
            var fallo = await _anonimo.PostAsJsonAsync("/api/auth/login", new { usuario = "ventas", password = "incorrecta" });
            Assert.Equal(HttpStatusCode.Unauthorized, fallo.StatusCode);
        }
        var bloqueado = await _anonimo.PostAsJsonAsync("/api/auth/login", new { usuario = "ventas", password = "ventas123" });
        Assert.Equal(HttpStatusCode.TooManyRequests, bloqueado.StatusCode);
        Assert.Equal("demasiados-intentos", (await LeerAsync(bloqueado)).GetProperty("error").GetString());
    }

    [Fact]
    public async Task AuditoriaSeEscribeSoloCuandoLaTransaccionConfirma()
    {
        var ventas = await ComoAsync("ventas", "ventas123");
        var fallido = await LeerAsync(await ventas.PostAsJsonAsync("/api/pedidos-venta", new
        {
            clienteId = 1,
            lineas = new[] { new { productoId = 5, cantidad = 9999m } },
        }));
        var idFallido = fallido.GetProperty("id").GetInt64();
        await ventas.PostAsync($"/api/pedidos-venta/{idFallido}/confirmar", null);
        var despachoFallido = await ventas.PostAsJsonAsync($"/api/pedidos-venta/{idFallido}/despachar", new { almacenId = 1 });
        Assert.Equal(HttpStatusCode.Conflict, despachoFallido.StatusCode);

        var admin = await ComoAsync("admin", "admin123");
        var eventosFallido = await LeerAsync(await admin.GetAsync("/api/auditoria?entidad=pedidos_venta&limite=200"));
        var delFallido = eventosFallido.EnumerateArray().Where(e => e.GetProperty("entidadId").GetString() == idFallido.ToString()).ToList();
        Assert.Contains(delFallido, e => e.GetProperty("accion").GetString() == "CREAR");
        Assert.Contains(delFallido, e => e.GetProperty("accion").GetString() == "CONFIRMAR");
        Assert.DoesNotContain(delFallido, e => e.GetProperty("accion").GetString() == "DESPACHAR");

        var correcto = await LeerAsync(await ventas.PostAsJsonAsync("/api/pedidos-venta", new
        {
            clienteId = 1,
            lineas = new[] { new { productoId = 1, cantidad = 1m } },
        }));
        var idCorrecto = correcto.GetProperty("id").GetInt64();
        await ventas.PostAsync($"/api/pedidos-venta/{idCorrecto}/confirmar", null);
        var despachoOk = await ventas.PostAsJsonAsync($"/api/pedidos-venta/{idCorrecto}/despachar", new { almacenId = 1 });
        Assert.Equal(HttpStatusCode.OK, despachoOk.StatusCode);
        var eventosOk = await LeerAsync(await admin.GetAsync("/api/auditoria?entidad=pedidos_venta&limite=200"));
        Assert.Contains(eventosOk.EnumerateArray(), e =>
            e.GetProperty("entidadId").GetString() == idCorrecto.ToString() && e.GetProperty("accion").GetString() == "DESPACHAR");
    }

    [Fact]
    public async Task PaginacionYRedondeoMonetarioFuncionan()
    {
        var ventas = await ComoAsync("ventas", "ventas123");
        var primeraPagina = await LeerAsync(await ventas.GetAsync("/api/productos?limite=3&desplazamiento=0"));
        var segundaPagina = await LeerAsync(await ventas.GetAsync("/api/productos?limite=3&desplazamiento=3"));
        Assert.Equal(3, primeraPagina.GetArrayLength());
        Assert.Equal(3, segundaPagina.GetArrayLength());
        Assert.NotEqual(primeraPagina[0].GetProperty("codigo").GetString(), segundaPagina[0].GetProperty("codigo").GetString());

        var pedido = await LeerAsync(await ventas.PostAsJsonAsync("/api/pedidos-venta", new
        {
            clienteId = 1,
            lineas = new[] { new { productoId = 1, cantidad = 3m, precioUnitario = 10.005m } },
        }));
        Assert.Equal(30.03m, pedido.GetProperty("subtotal").GetDecimal());
        Assert.Equal(5.41m, pedido.GetProperty("igv").GetDecimal());
        Assert.Equal(35.44m, pedido.GetProperty("total").GetDecimal());

        var dashboard = await LeerAsync(await ventas.GetAsync("/api/dashboard"));
        var ventasMes = dashboard.GetProperty("kpis").GetProperty("ventasMes").GetDecimal();
        Assert.Equal(decimal.Round(ventasMes, 2), ventasMes);
    }

    public void Dispose()
    {
        _anonimo.Dispose();
        _fabrica.Dispose();
        try { Directory.Delete(_carpeta, recursive: true); } catch { }
    }
}
