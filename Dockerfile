FROM mcr.microsoft.com/dotnet/sdk:11.0 AS source
WORKDIR /src
RUN apt-get update \
    && apt-get install -y --no-install-recommends python3 \
    && ln -sf /usr/bin/python3 /usr/local/bin/python \
    && rm -rf /var/lib/apt/lists/* \
    && dotnet workload install wasm-tools
COPY . .
RUN dotnet restore src/BusOwl.Api/BusOwl.Api.csproj
RUN dotnet restore src/BusOwl.Client/BusOwl.Client.csproj

FROM source AS api-publish
RUN dotnet publish src/BusOwl.Api/BusOwl.Api.csproj --configuration Release --no-restore --output /app/publish /p:UseAppHost=false

FROM source AS client-publish
RUN dotnet publish src/BusOwl.Client/BusOwl.Client.csproj --configuration Release --no-restore --output /app/publish /p:UseAppHost=false

FROM api-publish AS combined
COPY --from=client-publish /app/publish/wwwroot/ /app/publish/wwwroot/

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS final
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
COPY --from=combined /app/publish .
USER $APP_UID
ENTRYPOINT ["dotnet", "BusOwl.Api.dll"]
