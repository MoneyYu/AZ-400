FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
ARG VERSION=1.0.0
ARG SOURCE_REVISION_ID=local
ARG RESTORE_SOURCE=auto
COPY Directory.Build.props Directory.Build.targets ./
COPY src/ src/
COPY sample-data/ sample-data/
RUN set -eu; \
    if [ "$RESTORE_SOURCE" = "auto" ]; then set --; else set -- --source "$RESTORE_SOURCE"; fi; \
    dotnet restore src/Contoso.eShop.Web/Contoso.eShop.Web.csproj "$@" \
    -p:Version="${VERSION}" -p:SourceRevisionId="${SOURCE_REVISION_ID}" \
    && dotnet publish src/Contoso.eShop.Web/Contoso.eShop.Web.csproj \
    -c Release --no-restore -o /publish -p:UseAppHost=false \
    -p:Version="${VERSION}" -p:SourceRevisionId="${SOURCE_REVISION_ID}"

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080 \
    EShop__StateDataPath=/app/App_Data \
    TMPDIR=/app/App_Data
COPY --from=build /publish/ ./
RUN mkdir -p /app/App_Data && chown "$APP_UID" /app/App_Data
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Contoso.eShop.Web.dll"]
