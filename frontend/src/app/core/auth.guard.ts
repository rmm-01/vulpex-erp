import { CanActivateFn } from '@angular/router';
import { inject } from '@angular/core';
import { ErpService } from './erp.service';

export const authGuard: CanActivateFn = () => {
  const erp = inject(ErpService);
  return erp.usuario() ? true : inject(ErpService).usuario() ? true : false;
};
