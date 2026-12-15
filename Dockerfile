FROM node:24-alpine AS frontend
WORKDIR /app
COPY frontend/package*.json ./frontend/
RUN cd frontend && npm ci
COPY frontend/ ./frontend/
RUN cd frontend && npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY backend/ ./backend/
COPY --from=frontend /app/backend/src/VulpexErp.Api/wwwroot ./backend/src/VulpexErp.Api/wwwroot
RUN dotnet publish backend/src/VulpexErp.Api/VulpexErp.Api.csproj -c Release -o /out

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /out ./
ENV ASPNETCORE_URLS=http://0.0.0.0:5090
ENV ASPNETCORE_ENVIRONMENT=Production
ENV Erp__RutaBaseDatos=/data/vulpex-erp.db
EXPOSE 5090
VOLUME ["/data"]
ENTRYPOINT ["dotnet", "VulpexErp.Api.dll"]
