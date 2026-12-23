# syntax=docker/dockerfile:1

# ---------- Stage 1: Angular client ----------
FROM node:22-alpine AS client
WORKDIR /src/client
COPY choiapp.client/package.json choiapp.client/package-lock.json* ./
RUN npm ci --no-audit --no-fund || npm install --no-audit --no-fund
COPY choiapp.client/ ./
# Build goes to ../ChoiApp.Server/wwwroot relative to the client folder
RUN mkdir -p /src/ChoiApp.Server/wwwroot && npx ng build

# ---------- Stage 2: ASP.NET Core server ----------
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS server-build
WORKDIR /src
COPY ChoiApp.Server/ChoiApp.Server.csproj ChoiApp.Server/
RUN dotnet restore ChoiApp.Server/ChoiApp.Server.csproj
COPY ChoiApp.Server/ ChoiApp.Server/
RUN dotnet publish ChoiApp.Server/ChoiApp.Server.csproj -c Release -o /app/publish /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=server-build /app/publish ./
COPY --from=client /src/ChoiApp.Server/wwwroot ./wwwroot
ENV ASPNETCORE_URLS=http://0.0.0.0:8080 \
    ASPNETCORE_ENVIRONMENT=Production
EXPOSE 8080
ENTRYPOINT ["dotnet", "ChoiApp.Server.dll"]
