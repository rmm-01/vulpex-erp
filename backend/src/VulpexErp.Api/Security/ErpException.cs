namespace VulpexErp.Api.Security;

public sealed class ErpException(int status, string codigo, string mensaje) : Exception(mensaje)
{
    public int Status { get; } = status;
    public string Codigo { get; } = codigo;

    public static ErpException Invalido(string codigo, string mensaje) => new(StatusCodes.Status400BadRequest, codigo, mensaje);
    public static ErpException NoAutorizado(string codigo, string mensaje) => new(StatusCodes.Status401Unauthorized, codigo, mensaje);
    public static ErpException Prohibido(string codigo, string mensaje) => new(StatusCodes.Status403Forbidden, codigo, mensaje);
    public static ErpException NoEncontrado(string mensaje) => new(StatusCodes.Status404NotFound, "no-encontrado", mensaje);
    public static ErpException Conflicto(string codigo, string mensaje) => new(StatusCodes.Status409Conflict, codigo, mensaje);
}
