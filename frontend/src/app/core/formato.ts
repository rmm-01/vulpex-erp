export function numero(valor: unknown, decimales = 0): string {
  const n = Number(valor ?? 0);
  if (Number.isNaN(n)) return '0';
  return n.toLocaleString('es-PE', { minimumFractionDigits: decimales, maximumFractionDigits: decimales });
}

export function moneda(valor: unknown, decimales = 2): string {
  return `US$ ${numero(valor, decimales)}`;
}

export function fecha(valor: unknown): string {
  if (!valor) return '—';
  return String(valor).slice(0, 10);
}

export function etiquetaEstado(valor: unknown): string {
  return String(valor ?? '').replaceAll('_', ' ').replace(/^\w/, (c) => c.toUpperCase());
}

export function claseBadge(valor: unknown): string {
  const estado = String(valor ?? '').toLowerCase();
  if (['confirmado', 'despachado', 'recibida', 'recibido', 'completada', 'emitido', 'aprobada', 'presente', 'operativo', 'activo'].includes(estado)) return 'verde';
  if (['pendiente', 'borrador', 'abierto', 'en_analisis', 'en_progreso', 'en_taller', 'registrada', 'preventivo', 'correctivo'].includes(estado)) return 'ambar';
  if (['anulado', 'anulada', 'rechazada', 'falta', 'inactivo'].includes(estado)) return 'rojo';
  if (['despachado', 'facturado', 'vacaciones', 'permiso', 'info'].includes(estado)) return 'azul';
  return 'gris';
}

export function nombreMes(clave: string): string {
  const meses = ['ene', 'feb', 'mar', 'abr', 'may', 'jun', 'jul', 'ago', 'sep', 'oct', 'nov', 'dic'];
  const [, mes] = clave.split('-');
  return meses[Number(mes) - 1] ?? clave;
}
