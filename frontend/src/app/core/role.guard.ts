import { CanActivateFn, Router } from '@angular/router';
import { inject } from '@angular/core';
import { ErpService } from './erp.service';

export const roleGuard: CanActivateFn = (route) => {
  const erp = inject(ErpService);
  const router = inject(Router);
  if (!erp.usuario()) return router.createUrlTree(['/login']);
  const roles = (route.data?.['roles'] as string[] | undefined) ?? [];
  if (roles.length === 0 || erp.puede(...roles)) return true;
  return router.createUrlTree(['/dashboard']);
};
