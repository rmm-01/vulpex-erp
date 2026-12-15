import { claseBadge, etiquetaEstado, fecha, moneda, nombreMes, numero } from './formato';

export abstract class PaginaBase {
  protected readonly money = moneda;
  protected readonly num = numero;
  protected readonly fecha = fecha;
  protected readonly badge = claseBadge;
  protected readonly estado = etiquetaEstado;
  protected readonly mes = nombreMes;
  protected readonly fechaHora = (valor: unknown): string => String(valor ?? '').replace('T', ' ').slice(0, 19);
}
