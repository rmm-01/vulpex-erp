using VulpexErp.Api.Security;

namespace VulpexErp.Tests;

public sealed class PasswordHasherTests
{
    [Fact]
    public void HashYVerificacionFuncionan()
    {
        var hash = PasswordHasher.Hash("admin123");
        Assert.StartsWith("pbkdf2-sha256$", hash);
        Assert.True(PasswordHasher.Verificar("admin123", hash));
        Assert.False(PasswordHasher.Verificar("otra", hash));
        Assert.NotEqual(hash, PasswordHasher.Hash("admin123"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("texto")]
    [InlineData("pbkdf2-sha256$x$y$z")]
    public void HashInvalidoDevuelveFalso(string almacenado)
    {
        Assert.False(PasswordHasher.Verificar("admin123", almacenado));
    }
}
