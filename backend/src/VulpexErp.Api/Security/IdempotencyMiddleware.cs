namespace VulpexErp.Api.Security;

public sealed class IdempotencyMiddleware
{
    private static readonly HashSet<string> MetodosMutuantes = new(StringComparer.OrdinalIgnoreCase)
    {
        HttpMethods.Post, HttpMethods.Put, HttpMethods.Patch, HttpMethods.Delete,
    };

    private readonly RequestDelegate _siguiente;

    public IdempotencyMiddleware(RequestDelegate siguiente) => _siguiente = siguiente;

    public async Task InvokeAsync(HttpContext contexto, IdempotencyService servicio)
    {
        var claveCruda = contexto.Request.Headers["Idempotency-Key"].ToString().Trim();
        var aplicar = MetodosMutuantes.Contains(contexto.Request.Method)
            && contexto.Request.Path.StartsWithSegments("/api")
            && !contexto.Request.Path.StartsWithSegments("/api/auth/login")
            && !string.IsNullOrWhiteSpace(claveCruda);

        if (!aplicar)
        {
            await _siguiente(contexto);
            return;
        }

        if (claveCruda.Length > 100)
        {
            throw ErpException.Invalido("idempotency-key-invalida", "Idempotency-Key admite como máximo 100 caracteres.");
        }

        var usuario = contexto.User.Identity?.Name ?? "anonimo";
        var endpoint = $"{contexto.Request.Method.ToUpperInvariant()} {contexto.Request.Path}";
        var existente = await servicio.ObtenerAsync(usuario, claveCruda, endpoint);
        if (existente is not null)
        {
            contexto.Response.StatusCode = existente.Codigo;
            if (!string.IsNullOrWhiteSpace(existente.ContentType)) contexto.Response.ContentType = existente.ContentType;
            contexto.Response.ContentLength = existente.Cuerpo.Length;
            if (existente.Cuerpo.Length > 0) await contexto.Response.Body.WriteAsync(existente.Cuerpo);
            return;
        }

        var cuerpoOriginal = contexto.Response.Body;
        await using var buffer = new MemoryStream();
        contexto.Response.Body = buffer;
        try
        {
            await _siguiente(contexto);
        }
        finally
        {
            contexto.Response.Body = cuerpoOriginal;
        }

        var bytes = buffer.ToArray();
        if (contexto.Response.StatusCode is >= 200 and < 300)
        {
            contexto.Response.ContentType ??= "application/json; charset=utf-8";
            await servicio.GuardarAsync(usuario, claveCruda, endpoint, contexto.Response.StatusCode, contexto.Response.ContentType, bytes);
        }
        contexto.Response.ContentLength = bytes.Length;
        if (bytes.Length > 0) await contexto.Response.Body.WriteAsync(bytes);
    }
}
