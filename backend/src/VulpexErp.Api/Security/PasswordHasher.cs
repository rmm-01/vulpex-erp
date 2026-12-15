using System.Security.Cryptography;

namespace VulpexErp.Api.Security;

public static class PasswordHasher
{
    private const int Iteraciones = 100_000;
    private const int SaltBytes = 16;
    private const int HashBytes = 32;

    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iteraciones, HashAlgorithmName.SHA256, HashBytes);
        return $"pbkdf2-sha256${Iteraciones}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public static bool Verificar(string password, string almacenado)
    {
        try
        {
            var partes = almacenado.Split('$');
            if (partes.Length != 4 || partes[0] != "pbkdf2-sha256") return false;
            var iteraciones = int.Parse(partes[1]);
            var salt = Convert.FromBase64String(partes[2]);
            var esperado = Convert.FromBase64String(partes[3]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iteraciones, HashAlgorithmName.SHA256, esperado.Length);
            return CryptographicOperations.FixedTimeEquals(actual, esperado);
        }
        catch
        {
            return false;
        }
    }
}
