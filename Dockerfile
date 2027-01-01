FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY LifeTools.Api/LifeTools.Api.csproj LifeTools.Api/
RUN dotnet restore LifeTools.Api/LifeTools.Api.csproj

COPY LifeTools.Api/ LifeTools.Api/
RUN dotnet publish LifeTools.Api/LifeTools.Api.csproj \
    --configuration Release --no-restore --output /out -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080

COPY --from=build /out/ ./
USER app
ENTRYPOINT ["dotnet", "LifeTools.Api.dll"]
