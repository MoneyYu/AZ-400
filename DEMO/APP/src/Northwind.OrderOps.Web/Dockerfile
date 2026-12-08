# syntax=docker/dockerfile:1

# Build from the root of the demo app (the folder that holds Northwind.OrderOps.sln):
#   docker build --file src/Northwind.OrderOps.Web/Dockerfile --tag northwind-orderops:dev .
#
# No .git folder reaches the build, so stamp the image yourself when the page footer and /api/info should show the commit:
#   docker build --file src/Northwind.OrderOps.Web/Dockerfile --tag northwind-orderops:1.0.0 \
#     --build-arg VERSION=1.0.0 --build-arg SOURCE_REVISION_ID=$(git rev-parse HEAD) .
#
# Run it (local mode, port 8080 inside the container):
#   docker run --rm -p 8080:8080 northwind-orderops:dev

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Project files first, so the restore layer is reused until a package reference changes.
COPY Directory.Build.props .editorconfig ./
COPY src/Northwind.Pricing/Northwind.Pricing.csproj src/Northwind.Pricing/
COPY src/Northwind.OrderOps.Web/Northwind.OrderOps.Web.csproj src/Northwind.OrderOps.Web/
RUN dotnet restore src/Northwind.OrderOps.Web/Northwind.OrderOps.Web.csproj

COPY src/Northwind.Pricing/ src/Northwind.Pricing/
COPY src/Northwind.OrderOps.Web/ src/Northwind.OrderOps.Web/
COPY sample-data/ sample-data/

ARG VERSION
ARG SOURCE_REVISION_ID
RUN dotnet publish src/Northwind.OrderOps.Web/Northwind.OrderOps.Web.csproj \
        --configuration Release --no-restore --output /app/publish \
        -p:UseAppHost=false ${VERSION:+-p:Version=$VERSION} ${SOURCE_REVISION_ID:+-p:SourceRevisionId=$SOURCE_REVISION_ID}

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

# Local mode writes new orders and uploads below App_Data; the non-root user needs a folder it owns.
RUN mkdir -p /app/App_Data && chown "$APP_UID:$APP_UID" /app/App_Data
COPY --from=build /app/publish .

ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "Northwind.OrderOps.Web.dll"]
