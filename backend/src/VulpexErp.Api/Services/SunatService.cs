using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using VulpexErp.Api.Data;
using VulpexErp.Api.Security;

namespace VulpexErp.Api.Services;

/// <summary>
/// Emisión electrónica SIMULADA: arma un XML tipo UBL 2.1, aplica un resumen SHA-256 y lo firma
/// con XMLDSig-like RSA-SHA256, y genera un CDR simulado. No conecta con SUNAT ni usa certificado real.
/// </summary>
public sealed class SunatService
{
    private readonly ErpDatabase _db;
    private readonly AuditoriaService _auditoria;
    private readonly RSA _clave = RSA.Create(2048);

    public SunatService(ErpDatabase db, AuditoriaService auditoria)
    {
        _db = db;
        _auditoria = auditoria;
    }

    public async Task<Dictionary<string, object?>> EstadoAsync()
    {
        var parametros = await _db.QueryAsync("SELECT clave, valor FROM parametros WHERE clave IN ('ruc_emisor','razon_social_emisor','sunat_ambiente')");
        var mapa = parametros.ToDictionary(p => Convert.ToString(p["clave"])!, p => Convert.ToString(p["valor"]));
        return new Dictionary<string, object?>
        {
            ["ambiente"] = mapa.GetValueOrDefault("sunat_ambiente", "beta-simulado"),
            ["rucEmisor"] = mapa.GetValueOrDefault("ruc_emisor", "20123456789"),
            ["razonSocialEmisor"] = mapa.GetValueOrDefault("razon_social_emisor", "Vulpex Manufactura S.A.C."),
            ["algoritmoFirma"] = "RSA-SHA256 (simulado XMLDSig-like)",
            ["nota"] = "Módulo de demostración: no envía comprobantes a SUNAT ni representa validez tributaria real.",
        };
    }

    public async Task<List<Dictionary<string, object?>>> ListarComprobantesAsync()
    {
        return await _db.QueryAsync("""
            SELECT co.id AS comprobanteId, co.tipo, co.serie, co.numero,
                   co.serie || '-' || printf('%08d', co.numero) AS numeroCompleto,
                   co.fecha, c.nombre AS cliente, c.documento AS clienteDocumento,
                   co.subtotal, co.igv, co.total, co.estado,
                   COALESCE(ds.estado_sunat, 'pendiente') AS estadoSunat,
                   ds.codigo_respuesta AS codigoRespuesta, ds.descripcion_respuesta AS descripcionRespuesta,
                   ds.hash_cpe AS hashCpe, ds.fecha_envio AS fechaEnvio
            FROM comprobantes co
            JOIN clientes c ON c.id = co.cliente_id
            LEFT JOIN documentos_sunat ds ON ds.comprobante_id = co.id
            ORDER BY co.fecha DESC, co.id DESC LIMIT 200
            """);
    }

    public async Task<Dictionary<string, object?>> EmitirAsync(long comprobanteId, long actorId, string actor)
    {
        await using var conexion = _db.Abrir();
        using var tx = _db.IniciarTransaccion(conexion);
        var comprobante = await _db.QueryOneAsync(conexion, tx, """
            SELECT co.id, co.tipo, co.serie, co.numero, co.fecha, co.cliente_id AS clienteId, co.pedido_id AS pedidoId,
                   co.subtotal, co.igv, co.total, co.estado, c.documento AS clienteDocumento, c.nombre AS clienteNombre,
                   c.direccion AS clienteDireccion
            FROM comprobantes co JOIN clientes c ON c.id = co.cliente_id WHERE co.id = @id
            """, ("@id", comprobanteId)) ?? throw ErpException.NoEncontrado("Comprobante no encontrado.");
        if (Convert.ToString(comprobante["estado"]) != "emitido") throw ErpException.Conflicto("comprobante-anulado", "No se puede enviar un comprobante anulado.");
        var existente = await _db.QueryOneAsync(conexion, tx, "SELECT estado_sunat FROM documentos_sunat WHERE comprobante_id = @id", ("@id", comprobanteId));
        if (existente is not null && Convert.ToString(existente["estado_sunat"]) == "aceptado")
            throw ErpException.Conflicto("sunat-ya-aceptado", "El comprobante ya fue aceptado por la SUNAT simulada.");

        var ruc = Convert.ToString((await _db.QueryOneAsync(conexion, tx, "SELECT valor FROM parametros WHERE clave = 'ruc_emisor'"))?["valor"]) ?? "20123456789";
        var razon = Convert.ToString((await _db.QueryOneAsync(conexion, tx, "SELECT valor FROM parametros WHERE clave = 'razon_social_emisor'"))?["valor"]) ?? "Vulpex Manufactura S.A.C.";

        var lineas = new List<Dictionary<string, object?>>();
        if (comprobante["pedidoId"] is not null)
        {
            lineas = await _db.QueryAsync(conexion, tx, """
                SELECT p.codigo, p.nombre AS producto, p.unidad, l.cantidad, l.precio_unitario AS precio, l.subtotal
                FROM pedidos_venta_lineas l JOIN productos p ON p.id = l.producto_id
                WHERE l.pedido_id = @p ORDER BY l.id
                """, ("@p", comprobante["pedidoId"]));
        }
        var tipoCodigo = Convert.ToString(comprobante["tipo"]) == "boleta" ? "03" : "01";
        var numeroInterno = $"{comprobante["serie"]}-{Convert.ToInt64(comprobante["numero"]):00000000}";
        var fecha = Convert.ToString(comprobante["fecha"])!;
        var total = Convert.ToDecimal(comprobante["total"], CultureInfo.InvariantCulture).ToString("0.00", CultureInfo.InvariantCulture);
        var subtotal = Convert.ToDecimal(comprobante["subtotal"], CultureInfo.InvariantCulture).ToString("0.00", CultureInfo.InvariantCulture);
        var igv = Convert.ToDecimal(comprobante["igv"], CultureInfo.InvariantCulture).ToString("0.00", CultureInfo.InvariantCulture);

        var items = new StringBuilder();
        var contador = 0;
        foreach (var l in lineas)
        {
            contador++;
            var valorUnitario = Math.Round(Convert.ToDecimal(l["precio"], CultureInfo.InvariantCulture) / 1.18m, 2, MidpointRounding.AwayFromZero)
                .ToString("0.00", CultureInfo.InvariantCulture);
            items.Append($"""
                <cac:InvoiceLine>
                  <cbc:ID>{contador}</cbc:ID>
                  <cbc:InvoicedQuantity unitCode="{Esc(Convert.ToString(l["unidad"]) ?? "NIU")}">{Convert.ToDecimal(l["cantidad"], CultureInfo.InvariantCulture).ToString("0.##", CultureInfo.InvariantCulture)}</cbc:InvoicedQuantity>
                  <cbc:LineExtensionAmount currencyID="USD">{Convert.ToDecimal(l["subtotal"], CultureInfo.InvariantCulture).ToString("0.00", CultureInfo.InvariantCulture)}</cbc:LineExtensionAmount>
                  <cac:Item><cbc:Description>{Esc(Convert.ToString(l["producto"]))}</cbc:Description><cac:SellersItemIdentification><cbc:ID>{Esc(Convert.ToString(l["codigo"]))}</cbc:ID></cac:SellersItemIdentification></cac:Item>
                  <cac:Price><cbc:PriceAmount currencyID="USD">{valorUnitario}</cbc:PriceAmount></cac:Price>
                </cac:InvoiceLine>
                """);
        }
        if (contador == 0)
        {
            items.Append($"""
                <cac:InvoiceLine>
                  <cbc:ID>1</cbc:ID>
                  <cbc:InvoicedQuantity unitCode="NIU">1</cbc:InvoicedQuantity>
                  <cbc:LineExtensionAmount currencyID="USD">{subtotal}</cbc:LineExtensionAmount>
                  <cac:Item><cbc:Description>Servicio de demostración</cbc:Description></cac:Item>
                  <cac:Price><cbc:PriceAmount currencyID="USD">{subtotal}</cbc:PriceAmount></cac:Price>
                </cac:InvoiceLine>
                """);
        }

        var xml = $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2"
                     xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"
                     xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2"
                     xmlns:ds="http://www.w3.org/2000/09/xmldsig#">
              <cbc:UBLVersionID>2.1</cbc:UBLVersionID>
              <cbc:CustomizationID>2.0</cbc:CustomizationID>
              <cbc:ID>{Esc(numeroInterno)}</cbc:ID>
              <cbc:IssueDate>{Esc(fecha)}</cbc:IssueDate>
              <cbc:InvoiceTypeCode>{tipoCodigo}</cbc:InvoiceTypeCode>
              <cbc:DocumentCurrencyCode>USD</cbc:DocumentCurrencyCode>
              <cac:AccountingSupplierParty>
                <cac:Party>
                  <cac:PartyIdentification><cbc:ID schemeID="6">{Esc(ruc)}</cbc:ID></cac:PartyIdentification>
                  <cac:PartyLegalEntity><cbc:RegistrationName>{Esc(razon)}</cbc:RegistrationName></cac:PartyLegalEntity>
                </cac:Party>
              </cac:AccountingSupplierParty>
              <cac:AccountingCustomerParty>
                <cac:Party>
                  <cac:PartyIdentification><cbc:ID schemeID="6">{Esc(Convert.ToString(comprobante["clienteDocumento"]))}</cbc:ID></cac:PartyIdentification>
                  <cac:PartyLegalEntity><cbc:RegistrationName>{Esc(Convert.ToString(comprobante["clienteNombre"]))}</cbc:RegistrationName></cac:PartyLegalEntity>
                </cac:Party>
              </cac:AccountingCustomerParty>
              <cac:TaxTotal>
                <cbc:TaxAmount currencyID="USD">{igv}</cbc:TaxAmount>
                <cac:TaxSubtotal>
                  <cbc:TaxableAmount currencyID="USD">{subtotal}</cbc:TaxableAmount>
                  <cbc:TaxAmount currencyID="USD">{igv}</cbc:TaxAmount>
                  <cac:TaxCategory><cac:TaxScheme><cbc:ID>1000</cbc:ID><cbc:Name>IGV</cbc:Name></cac:TaxScheme></cac:TaxCategory>
                </cac:TaxSubtotal>
              </cac:TaxTotal>
              <cac:LegalMonetaryTotal>
                <cbc:LineExtensionAmount currencyID="USD">{subtotal}</cbc:LineExtensionAmount>
                <cbc:TaxInclusiveAmount currencyID="USD">{total}</cbc:TaxInclusiveAmount>
                <cbc:PayableAmount currencyID="USD">{total}</cbc:PayableAmount>
              </cac:LegalMonetaryTotal>
              {items}
            </Invoice>
            """;

        var digest = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(xml)));
        var firma = Convert.ToBase64String(_clave.SignData(Encoding.UTF8.GetBytes(digest), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        var firmaXml = $"""
            <ds:Signature Id="SignatureVulpexDemo">
              <ds:SignedInfo>
                <ds:CanonicalizationMethod Algorithm="http://www.w3.org/TR/2001/REC-xml-c14n-20010315"/>
                <ds:SignatureMethod Algorithm="http://www.w3.org/2001/04/xmldsig-more#rsa-sha256"/>
                <ds:Reference URI="">
                  <ds:DigestMethod Algorithm="http://www.w3.org/2001/04/xmlenc#sha256"/>
                  <ds:DigestValue>{digest}</ds:DigestValue>
                </ds:Reference>
              </ds:SignedInfo>
              <ds:SignatureValue>{firma}</ds:SignatureValue>
              <ds:KeyInfo><ds:KeyName>Vulpex-Demo-Simulado</ds:KeyName></ds:KeyInfo>
            </ds:Signature>
            """;
        var xmlFirmado = xml.Replace("</Invoice>", $"{firmaXml}</Invoice>");
        var hashCpe = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(xmlFirmado))).ToLowerInvariant();

        var rechazado = Convert.ToDecimal(comprobante["total"], CultureInfo.InvariantCulture) <= 0
            || (Convert.ToString(comprobante["clienteDocumento"]) ?? string.Empty).StartsWith("00000000", StringComparison.Ordinal);
        var estadoSunat = rechazado ? "rechazado" : "aceptado";
        var codigo = rechazado ? "2017" : "0";
        var descripcion = rechazado
            ? "El documento no cumple validaciones básicas simuladas."
            : $"El comprobante {numeroInterno} ha sido aceptado (SUNAT simulada).";
        var cdr = $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <ApplicationResponse xmlns="urn:oasis:names:specification:ubl:schema:xsd:ApplicationResponse-2"
                                 xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2"
                                 xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2">
              <cbc:ID>{Esc(hashCpe[..16])}</cbc:ID>
              <cbc:IssueDate>{Esc(DateTime.UtcNow.ToString("yyyy-MM-dd"))}</cbc:IssueDate>
              <cac:DocumentResponse>
                <cac:Response>
                  <cbc:ReferenceID>{Esc(numeroInterno)}</cbc:ReferenceID>
                  <cbc:ResponseCode>{codigo}</cbc:ResponseCode>
                  <cbc:Description>{Esc(descripcion)}</cbc:Description>
                </cac:Response>
              </cac:DocumentResponse>
            </ApplicationResponse>
            """;

        var ahora = DateTime.UtcNow.ToString("s");
        await _db.ExecAsync(conexion, tx, """
            INSERT INTO documentos_sunat (comprobante_id, estado_sunat, codigo_respuesta, descripcion_respuesta, xml_firmado, firma_sha256, hash_cpe, cdr_xml, fecha_envio)
            VALUES (@c, @e, @co, @d, @x, @fs, @h, @cdr, @f)
            ON CONFLICT(comprobante_id) DO UPDATE SET
              estado_sunat = excluded.estado_sunat, codigo_respuesta = excluded.codigo_respuesta,
              descripcion_respuesta = excluded.descripcion_respuesta, xml_firmado = excluded.xml_firmado,
              firma_sha256 = excluded.firma_sha256, hash_cpe = excluded.hash_cpe, cdr_xml = excluded.cdr_xml, fecha_envio = excluded.fecha_envio
            """, ("@c", comprobanteId), ("@e", estadoSunat), ("@co", codigo), ("@d", descripcion), ("@x", xmlFirmado),
            ("@fs", firma), ("@h", hashCpe), ("@cdr", cdr), ("@f", ahora));
        await _auditoria.RegistrarEnTransaccionAsync(conexion, tx, actorId, actor, "SUNAT", "comprobantes", comprobanteId.ToString(), $"{numeroInterno} → {estadoSunat} ({codigo})");
        tx.Commit();

        return (await _db.QueryOneAsync("""
            SELECT ds.comprobante_id AS comprobanteId, co.serie || '-' || printf('%08d', co.numero) AS numeroCompleto,
                   ds.estado_sunat AS estadoSunat, ds.codigo_respuesta AS codigoRespuesta,
                   ds.descripcion_respuesta AS descripcionRespuesta, ds.firma_sha256 AS firmaSha256,
                   ds.hash_cpe AS hashCpe, ds.fecha_envio AS fechaEnvio
            FROM documentos_sunat ds JOIN comprobantes co ON co.id = ds.comprobante_id WHERE ds.comprobante_id = @c
            """, ("@c", comprobanteId)))!;
    }

    public async Task<string> ObtenerXmlAsync(long comprobanteId)
    {
        var fila = await _db.QueryOneAsync("SELECT xml_firmado AS xml FROM documentos_sunat WHERE comprobante_id = @c", ("@c", comprobanteId))
            ?? throw ErpException.NoEncontrado("El comprobante no tiene XML generado.");
        return Convert.ToString(fila["xml"]) ?? string.Empty;
    }

    public async Task<Dictionary<string, object?>> DarBajaAsync(long comprobanteId, long actorId, string actor)
    {
        await using var conexion = _db.Abrir();
        using var tx = _db.IniciarTransaccion(conexion);
        var doc = await _db.QueryOneAsync(conexion, tx, "SELECT comprobante_id AS id, estado_sunat AS estado FROM documentos_sunat WHERE comprobante_id = @c", ("@c", comprobanteId))
            ?? throw ErpException.NoEncontrado("El comprobante no tiene documento SUNAT simulado.");
        if (Convert.ToString(doc["estado"]) is "baja_aceptada" or "rechazado")
            throw ErpException.Conflicto("estado-invalido", "El documento no puede darse de baja en su estado actual.");
        var descripcion = "Comunicación de baja aceptada (SUNAT simulada).";
        var cdr = $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <ApplicationResponse xmlns="urn:oasis:names:specification:ubl:schema:xsd:ApplicationResponse-2">
              <cbc:ResponseCode xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2">0</cbc:ResponseCode>
              <cbc:Description xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2">{Esc(descripcion)}</cbc:Description>
            </ApplicationResponse>
            """;
        await _db.ExecAsync(conexion, tx, "UPDATE documentos_sunat SET estado_sunat = 'baja_aceptada', descripcion_respuesta = @d, cdr_xml = @c WHERE comprobante_id = @id",
            ("@d", descripcion), ("@c", cdr), ("@id", comprobanteId));
        await _auditoria.RegistrarEnTransaccionAsync(conexion, tx, actorId, actor, "BAJA", "sunat", comprobanteId.ToString(), descripcion);
        tx.Commit();
        return (await _db.QueryOneAsync("SELECT comprobante_id AS comprobanteId, estado_sunat AS estadoSunat, descripcion_respuesta AS descripcionRespuesta FROM documentos_sunat WHERE comprobante_id = @c", ("@c", comprobanteId)))!;
    }

    private static string Esc(string? valor) =>
        (valor ?? string.Empty).Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&apos;");
}
