import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { catchError, throwError } from 'rxjs';

export const authInterceptor: HttpInterceptorFn = (req, next) => {
  if (!req.url.startsWith('/api')) return next(req);

  let peticion = req;
  try {
    const crudo = localStorage.getItem('vulpex_erp_sesion');
    const token = crudo ? JSON.parse(crudo).token : null;
    if (token) peticion = req.clone({ setHeaders: { Authorization: `Bearer ${token}` } });
  } catch {
    // Sesión corrupta: se continúa sin token y el backend responderá 401.
  }

  return next(peticion).pipe(
    catchError((error: HttpErrorResponse) => {
      if (error.status === 401 && !req.url.includes('/api/auth/login')) {
        localStorage.removeItem('vulpex_erp_sesion');
        window.location.href = '/login';
      }
      return throwError(() => error);
    }),
  );
};
