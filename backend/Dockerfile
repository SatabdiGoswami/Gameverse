FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY backend/GameVerse.Api/GameVerse.Api.csproj backend/GameVerse.Api/
RUN dotnet restore backend/GameVerse.Api/GameVerse.Api.csproj
COPY backend/GameVerse.Api/ backend/GameVerse.Api/
RUN dotnet publish backend/GameVerse.Api/GameVerse.Api.csproj -c Release --no-restore -o /out /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /out .
RUN mkdir /app/logs && chown $APP_UID:$APP_UID /app/logs
ENV ASPNETCORE_HTTP_PORTS=8080
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "GameVerse.Api.dll"]
