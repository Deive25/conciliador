# Um Dockerfile, duas imagens: `--target api` e `--target worker`.
# A versão do SDK acompanha o global.json: a imagem e o CI compilam com o mesmo SDK.
FROM mcr.microsoft.com/dotnet/sdk:10.0.403 AS build
WORKDIR /fonte

# Primeiro só os arquivos de dependências: enquanto eles não mudam, o restore fica em cache.
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/Conciliador.Dominio/Conciliador.Dominio.csproj src/Conciliador.Dominio/
COPY src/Conciliador.Processamento/Conciliador.Processamento.csproj src/Conciliador.Processamento/
COPY src/Conciliador.Api/Conciliador.Api.csproj src/Conciliador.Api/
COPY src/Conciliador.Worker/Conciliador.Worker.csproj src/Conciliador.Worker/
RUN dotnet restore src/Conciliador.Api/Conciliador.Api.csproj \
 && dotnet restore src/Conciliador.Worker/Conciliador.Worker.csproj

COPY src/ src/
COPY exemplos/ exemplos/
RUN dotnet publish src/Conciliador.Api/Conciliador.Api.csproj -c Release --no-restore -o /publicado/api \
 && dotnet publish src/Conciliador.Worker/Conciliador.Worker.csproj -c Release --no-restore -o /publicado/worker

# Alvo da API: só o runtime, com usuário sem privilégio.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS api
WORKDIR /app
COPY --from=build /publicado/api .
# A pasta de entrada nasce com o dono sem privilégio, e o volume nomeado herda essa permissão na 1ª vez.
RUN mkdir -p /dados/entrada && chown $APP_UID /dados/entrada
USER $APP_UID
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "Conciliador.Api.dll"]

# Alvo do Worker: não escuta porta nenhuma.
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS worker
WORKDIR /app
COPY --from=build /publicado/worker .
RUN mkdir -p /dados/entrada && chown $APP_UID /dados/entrada
USER $APP_UID
ENTRYPOINT ["dotnet", "Conciliador.Worker.dll"]
