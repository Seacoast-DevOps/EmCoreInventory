FROM node:24-bookworm-slim AS web-build
WORKDIR /src
COPY package.json .npmrc ./
COPY src/web/package.json src/web/
RUN npm install --workspace @emcore/web --ignore-scripts
COPY src/web/index.html src/web/vite.config.js src/web/
COPY src/web/public src/web/public
COPY src/web/src src/web/src
RUN npm run build:client

FROM caddy:2-alpine AS web
COPY --from=web-build /src/src/web/dist /srv
COPY deploy/Caddyfile /etc/caddy/Caddyfile
EXPOSE 8081

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS api-build
WORKDIR /src
COPY src/api/EmCoreInventory.Api.csproj src/api/
RUN dotnet restore src/api/EmCoreInventory.Api.csproj
COPY src/api src/api
RUN dotnet publish src/api/EmCoreInventory.Api.csproj --no-restore -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS api
WORKDIR /app
COPY --from=api-build /app ./
ENV ASPNETCORE_URLS=http://+:8080 \
    EMCORE_SECURE_COOKIE=1 \
    Identity__AllowInitialSetup=false
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "EmCoreInventory.Api.dll"]
