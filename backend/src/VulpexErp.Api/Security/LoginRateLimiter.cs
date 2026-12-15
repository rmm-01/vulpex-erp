using System.Collections.Concurrent;

namespace VulpexErp.Api.Security;

/// <summary>Bloqueo temporal por usuario+IP tras 5 intentos fallidos en una ventana de 5 minutos.</summary>
public sealed class LoginRateLimiter
{
    private const int MaximoFallos = 5;
    private static readonly TimeSpan Ventana = TimeSpan.FromMinutes(5);
    private readonly ConcurrentDictionary<string, List<DateTime>> _fallos = new(StringComparer.OrdinalIgnoreCase);

    public bool EstaBloqueado(string clave, out TimeSpan espera)
    {
        espera = TimeSpan.Zero;
        if (!_fallos.TryGetValue(clave, out var lista)) return false;
        lock (lista)
        {
            var desde = DateTime.UtcNow - Ventana;
            lista.RemoveAll(f => f < desde);
            if (lista.Count < MaximoFallos) return false;
            espera = lista[0] + Ventana - DateTime.UtcNow;
            if (espera < TimeSpan.Zero) espera = TimeSpan.FromSeconds(1);
            return true;
        }
    }

    public void RegistrarFallo(string clave)
    {
        var lista = _fallos.GetOrAdd(clave, _ => new List<DateTime>());
        lock (lista)
        {
            var desde = DateTime.UtcNow - Ventana;
            lista.RemoveAll(f => f < desde);
            lista.Add(DateTime.UtcNow);
            if (lista.Count > MaximoFallos) lista.RemoveRange(0, lista.Count - MaximoFallos);
        }
    }

    public void Limpiar(string clave) => _fallos.TryRemove(clave, out _);
}
