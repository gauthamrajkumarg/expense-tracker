FROM mcr.microsoft.com/dotnet/sdk:10.0.401-noble AS build
WORKDIR /src
COPY backend/ backend/
RUN dotnet restore backend/src/ExpenseTracker.Api/ExpenseTracker.Api.csproj
RUN dotnet publish backend/src/ExpenseTracker.Api/ExpenseTracker.Api.csproj \
    -c Release --no-restore -o /out /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0.12-noble AS runtime
RUN apt-get update && apt-get install -y --no-install-recommends curl ca-certificates \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /out/ ./
ENV ASPNETCORE_URLS=http://+:5000 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_CLI_HOME=/tmp \
    TMPDIR=/tmp
USER $APP_UID
EXPOSE 5000
STOPSIGNAL SIGTERM
HEALTHCHECK --interval=10s --timeout=3s --start-period=20s --retries=5 \
    CMD curl --fail --silent --show-error http://127.0.0.1:5000/health >/dev/null || exit 1
ENTRYPOINT ["dotnet", "ExpenseTracker.Api.dll"]
