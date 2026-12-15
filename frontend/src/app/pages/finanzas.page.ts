import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ErpService } from '../core/erp.service';
import { Fila } from '../core/models';
import { PaginaBase } from '../core/pagina-base';

@Component({
  selector: 'app-finanzas',
  imports: [FormsModule],
  template: `
    <header class="pagina-cabecera">
      <div>
        <h1>Finanzas</h1>
        <p>Cuentas por cobrar, cuentas por pagar, pagos parciales y notas de crédito/débito</p>
      </div>
      <div class="acciones"><button class="btn" type="button" (click)="cargar()">Actualizar</button></div>
    </header>

    @if (aviso(); as mensaje) { <div class="aviso" [class.aviso-error]="esError()" [class.aviso-ok]="!esError()">{{ mensaje }}</div> }

    <div class="kpi-grid">
      <div class="kpi destacado"><span>Por cobrar</span><strong>{{ money(resumen()?.['totalPorCobrar'] ?? 0) }}</strong><small>Saldo de comprobantes emitidos</small></div>
      <div class="kpi alerta"><span>Por pagar</span><strong>{{ money(resumen()?.['totalPorPagar'] ?? 0) }}</strong><small>Saldo de órdenes recibidas</small></div>
      <div class="kpi"><span>Cobrado acumulado</span><strong>{{ money(resumen()?.['cobrado'] ?? 0) }}</strong><small>Pagos de clientes</small></div>
      <div class="kpi"><span>Flujo neto</span><strong>{{ money(resumen()?.['flujoNeto'] ?? 0) }}</strong><small>Cobrado menos pagado</small></div>
    </div>

    <div class="tabs">
      <button class="tab" [class.activo]="tab() === 'cxc'" type="button" (click)="tab.set('cxc')">Cuentas por cobrar</button>
      <button class="tab" [class.activo]="tab() === 'cxp'" type="button" (click)="tab.set('cxp')">Cuentas por pagar</button>
      <button class="tab" [class.activo]="tab() === 'pagos'" type="button" (click)="tab.set('pagos')">Movimientos de caja</button>
    </div>

    @if (tab() === 'cxc') {
      <div class="tabla-card">
        <div class="tabla-card-cabecera"><h2>Comprobantes emitidos</h2></div>
        <div class="tabla-envoltorio">
          <table class="tabla">
            <thead><tr><th>Comprobante</th><th>Fecha</th><th>Cliente</th><th class="num">Total</th><th class="num">N. crédito</th><th class="num">N. débito</th><th class="num">Pagado</th><th class="num">Saldo</th><th>Acciones</th></tr></thead>
            <tbody>
              @for (c of cxc(); track c['comprobanteId']) {
                <tr>
                  <td class="mono principal">{{ c['numeroCompleto'] }}</td>
                  <td>{{ fecha(c['fecha']) }}</td>
                  <td>{{ c['cliente'] }}</td>
                  <td class="num">{{ money(c['total']) }}</td>
                  <td class="num">{{ money(c['notasCredito']) }}</td>
                  <td class="num">{{ money(c['notasDebito']) }}</td>
                  <td class="num">{{ money(c['pagado']) }}</td>
                  <td class="num"><span class="badge {{ c['saldo'] > 0 ? 'ambar' : 'verde' }}">{{ money(c['saldo']) }}</span></td>
                  <td>
                    <div class="acciones-celda">
                      @if (c['saldo'] > 0 && puedeFinanzas()) { <button class="btn btn-sm btn-exito" type="button" (click)="abrirCobro(c)">Cobrar</button> }
                      @if (c['saldo'] > 0 && puedeNota()) { <button class="btn btn-sm" type="button" (click)="abrirNota(c)">Nota</button> }
                    </div>
                  </td>
                </tr>
              } @empty {
                <tr><td colspan="9" class="vacio">Sin comprobantes emitidos.</td></tr>
              }
            </tbody>
          </table>
        </div>
      </div>
    }

    @if (tab() === 'cxp') {
      <div class="tabla-card">
        <div class="tabla-card-cabecera"><h2>Órdenes de compra recibidas</h2></div>
        <div class="tabla-envoltorio">
          <table class="tabla">
            <thead><tr><th>Orden</th><th>Fecha</th><th>Proveedor</th><th class="num">Total</th><th class="num">Pagado</th><th class="num">Saldo</th><th>Acciones</th></tr></thead>
            <tbody>
              @for (o of cxp(); track o['ordenId']) {
                <tr>
                  <td class="mono principal">{{ o['numero'] }}</td>
                  <td>{{ fecha(o['fecha']) }}</td>
                  <td>{{ o['proveedor'] }}</td>
                  <td class="num">{{ money(o['total']) }}</td>
                  <td class="num">{{ money(o['pagado']) }}</td>
                  <td class="num"><span class="badge {{ o['saldo'] > 0 ? 'ambar' : 'verde' }}">{{ money(o['saldo']) }}</span></td>
                  <td>
                    @if (o['saldo'] > 0 && puedeFinanzas()) { <button class="btn btn-sm btn-exito" type="button" (click)="abrirPago(o)">Pagar</button> }
                  </td>
                </tr>
              } @empty {
                <tr><td colspan="7" class="vacio">Sin órdenes recibidas.</td></tr>
              }
            </tbody>
          </table>
        </div>
      </div>
    }

    @if (tab() === 'pagos') {
      <div class="tabla-card">
        <div class="tabla-card-cabecera"><h2>Pagos y cobros registrados</h2></div>
        <div class="tabla-envoltorio">
          <table class="tabla">
            <thead><tr><th>ID</th><th>Tipo</th><th>Fecha</th><th>Documento</th><th class="num">Monto</th><th>Medio</th><th>Referencia</th><th>Usuario</th></tr></thead>
            <tbody>
              @for (p of pagos(); track p['id']) {
                <tr>
                  <td class="mono">#{{ p['id'] }}</td>
                  <td><span class="badge {{ p['tipo'] === 'cobro' ? 'verde' : 'rojo' }}">{{ estado(p['tipo']) }}</span></td>
                  <td>{{ fecha(p['fecha']) }}</td>
                  <td class="mono">{{ p['documento'] }}</td>
                  <td class="num principal">{{ money(p['monto']) }}</td>
                  <td>{{ p['medio'] }}</td>
                  <td>{{ p['referencia'] || '—' }}</td>
                  <td>{{ p['usuario'] || '—' }}</td>
                </tr>
              } @empty {
                <tr><td colspan="8" class="vacio">Sin movimientos registrados.</td></tr>
              }
            </tbody>
          </table>
        </div>
      </div>
    }

    @if (modalPago()) {
      <div class="modal-fondo" (click)="modalPago.set(false)"></div>
      <div class="modal">
        <div class="modal-cabecera">
          <div><h2>{{ pagoForm.tipo === 'cobro' ? 'Registrar cobro' : 'Registrar pago' }}</h2><p>{{ pagoForm.documento }} · saldo {{ money(pagoForm.saldo) }}</p></div>
          <button class="btn-cerrar" type="button" (click)="modalPago.set(false)">✕</button>
        </div>
        <div class="modal-cuerpo">
          <div class="form-grid">
            <label class="campo"><span>Monto</span><input type="number" min="0.01" step="0.01" [(ngModel)]="pagoForm.monto" /></label>
            <label class="campo"><span>Medio</span><select [(ngModel)]="pagoForm.medio"><option>Transferencia</option><option>Efectivo</option><option>Cheque</option><option>Tarjeta</option></select></label>
            <label class="campo"><span>Referencia</span><input type="text" [(ngModel)]="pagoForm.referencia" /></label>
            <label class="campo ancho-total"><span>Nota</span><input type="text" [(ngModel)]="pagoForm.nota" /></label>
          </div>
        </div>
        <div class="modal-pie">
          <button class="btn" type="button" (click)="modalPago.set(false)">Cancelar</button>
          <button class="btn btn-primario" type="button" [disabled]="guardando()" (click)="guardarPago()">Registrar</button>
        </div>
      </div>
    }

    @if (modalNota()) {
      <div class="modal-fondo" (click)="modalNota.set(false)"></div>
      <div class="modal">
        <div class="modal-cabecera">
          <div><h2>Nota de crédito / débito</h2><p>{{ notaForm.documento }} · saldo {{ money(notaForm.saldo) }}</p></div>
          <button class="btn-cerrar" type="button" (click)="modalNota.set(false)">✕</button>
        </div>
        <div class="modal-cuerpo">
          <div class="form-grid">
            <label class="campo"><span>Tipo</span><select [(ngModel)]="notaForm.tipo"><option value="credito">Crédito</option><option value="debito">Débito</option></select></label>
            <label class="campo"><span>Monto</span><input type="number" min="0.01" step="0.01" [(ngModel)]="notaForm.monto" /></label>
            <label class="campo ancho-total"><span>Motivo</span><input type="text" [(ngModel)]="notaForm.motivo" /></label>
          </div>
        </div>
        <div class="modal-pie">
          <button class="btn" type="button" (click)="modalNota.set(false)">Cancelar</button>
          <button class="btn btn-primario" type="button" [disabled]="guardando()" (click)="guardarNota()">Emitir nota</button>
        </div>
      </div>
    }
  `,
})
export class FinanzasPage extends PaginaBase implements OnInit {
  private readonly erp = inject(ErpService);
  readonly tab = signal<'cxc' | 'cxp' | 'pagos'>('cxc');
  readonly resumen = signal<Fila | null>(null);
  readonly cxc = signal<Fila[]>([]);
  readonly cxp = signal<Fila[]>([]);
  readonly pagos = signal<Fila[]>([]);
  readonly aviso = signal<string | null>(null);
  readonly esError = signal(false);
  readonly guardando = signal(false);
  readonly modalPago = signal(false);
  readonly modalNota = signal(false);
  readonly puedeFinanzas = computed(() => this.erp.puede('VENTAS', 'LOGISTICA', 'GERENCIA'));
  readonly puedeNota = computed(() => this.erp.puede('VENTAS'));

  pagoForm = { tipo: 'cobro', comprobanteId: null as number | null, ordenCompraId: null as number | null, documento: '', saldo: 0, monto: 0, medio: 'Transferencia', referencia: '', nota: '' };
  notaForm = { comprobanteId: 0, documento: '', saldo: 0, tipo: 'credito', monto: 0, motivo: '' };

  ngOnInit(): void { this.cargar(); }

  cargar(): void {
    this.erp.get<Fila>('/api/finanzas/resumen').subscribe({ next: (r) => this.resumen.set(r), error: (e) => this.mostrar(this.erp.mensajeError(e), true) });
    this.erp.get<Fila[]>('/api/finanzas/cuentas-por-cobrar').subscribe({ next: (r) => this.cxc.set(r), error: (e) => this.mostrar(this.erp.mensajeError(e), true) });
    this.erp.get<Fila[]>('/api/finanzas/cuentas-por-pagar').subscribe({ next: (r) => this.cxp.set(r), error: (e) => this.mostrar(this.erp.mensajeError(e), true) });
    this.erp.get<Fila[]>('/api/finanzas/pagos').subscribe({ next: (r) => this.pagos.set(r), error: (e) => this.mostrar(this.erp.mensajeError(e), true) });
  }

  mostrar(mensaje: string, error = false): void { this.aviso.set(mensaje); this.esError.set(error); }

  abrirCobro(c: Fila): void {
    this.pagoForm = { tipo: 'cobro', comprobanteId: Number(c['comprobanteId']), ordenCompraId: null, documento: c['numeroCompleto'], saldo: Number(c['saldo']), monto: Number(c['saldo']), medio: 'Transferencia', referencia: '', nota: '' };
    this.modalPago.set(true);
  }

  abrirPago(o: Fila): void {
    this.pagoForm = { tipo: 'pago', comprobanteId: null, ordenCompraId: Number(o['ordenId']), documento: o['numero'], saldo: Number(o['saldo']), monto: Number(o['saldo']), medio: 'Transferencia', referencia: '', nota: '' };
    this.modalPago.set(true);
  }

  guardarPago(): void {
    if (this.guardando()) return;
    this.guardando.set(true);
    this.erp.post('/api/finanzas/pagos', {
      tipo: this.pagoForm.tipo, comprobanteId: this.pagoForm.comprobanteId, ordenCompraId: this.pagoForm.ordenCompraId,
      monto: Number(this.pagoForm.monto), medio: this.pagoForm.medio, referencia: this.pagoForm.referencia, nota: this.pagoForm.nota,
    }).subscribe({
      next: () => { this.guardando.set(false); this.modalPago.set(false); this.mostrar(`${this.pagoForm.tipo === 'cobro' ? 'Cobro' : 'Pago'} registrado.`); this.cargar(); },
      error: (e) => { this.guardando.set(false); this.mostrar(this.erp.mensajeError(e), true); },
    });
  }

  abrirNota(c: Fila): void {
    this.notaForm = { comprobanteId: Number(c['comprobanteId']), documento: c['numeroCompleto'], saldo: Number(c['saldo']), tipo: 'credito', monto: 0, motivo: '' };
    this.modalNota.set(true);
  }

  guardarNota(): void {
    if (this.guardando()) return;
    this.guardando.set(true);
    this.erp.post(`/api/comprobantes/${this.notaForm.comprobanteId}/notas`, {
      tipo: this.notaForm.tipo, motivo: this.notaForm.motivo, monto: Number(this.notaForm.monto),
    }).subscribe({
      next: () => { this.guardando.set(false); this.modalNota.set(false); this.mostrar('Nota registrada.'); this.cargar(); },
      error: (e) => { this.guardando.set(false); this.mostrar(this.erp.mensajeError(e), true); },
    });
  }
}
