FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/Ppe.Domain/Ppe.Domain.csproj src/Ppe.Domain/
COPY src/Ppe.Application/Ppe.Application.csproj src/Ppe.Application/
COPY src/Ppe.Infrastructure/Ppe.Infrastructure.csproj src/Ppe.Infrastructure/
COPY src/Ppe.Api/Ppe.Api.csproj src/Ppe.Api/
RUN dotnet restore src/Ppe.Api/Ppe.Api.csproj
COPY src/ src/
RUN dotnet publish src/Ppe.Api/Ppe.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
# D-DEPLOY-1: the shared media volume is created from /data/media, so it is owned by
# uid 10001 (the backend and the AI worker both run as 10001).
RUN apt-get update && apt-get upgrade -y && apt-get install -y --no-install-recommends curl && rm -rf /var/lib/apt/lists/* \
    && useradd --create-home --uid 10001 ppe \
    && mkdir -p /data/media/snapshots && chown -R 10001:10001 /data
COPY --from=build /app .
USER 10001
# 8080 = public API; 8081 = internal routes (/internal/*), never published to the host.
ENV ASPNETCORE_URLS=http://+:8080;http://+:8081
ENV Internal__Port=8081
EXPOSE 8080
HEALTHCHECK --interval=15s --timeout=5s --retries=8 CMD curl -fsS http://127.0.0.1:8080/health/live || exit 1
ENTRYPOINT ["dotnet", "Ppe.Api.dll"]
