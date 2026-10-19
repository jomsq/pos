# Build stage (context: repo root)
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restore first so the package layer is cached until a project file changes.
COPY src/Contracts/Contracts.csproj src/Contracts/
COPY src/Pricing/Pricing.csproj src/Pricing/
COPY src/UI/UI.csproj src/UI/
COPY src/Web/Web.csproj src/Web/
RUN dotnet restore src/Web/Web.csproj

COPY src/Contracts/ src/Contracts/
COPY src/Pricing/ src/Pricing/
COPY src/UI/ src/UI/
COPY src/Web/ src/Web/
RUN dotnet publish src/Web/Web.csproj -c Release -o /app/publish --no-restore

# Serve stage (non-root nginx, listens on 8080)
FROM nginxinc/nginx-unprivileged:alpine
COPY docker/web-nginx.conf.template /etc/nginx/templates/default.conf.template
COPY --from=build /app/publish/wwwroot /usr/share/nginx/html
EXPOSE 8080
