FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY src/Shared.Contracts/Shared.Contracts.csproj src/Shared.Contracts/
COPY src/Backend.Api/Backend.Api.csproj src/Backend.Api/
RUN dotnet restore src/Backend.Api/Backend.Api.csproj

COPY src/Shared.Contracts/ src/Shared.Contracts/
COPY src/Backend.Api/ src/Backend.Api/
RUN dotnet publish src/Backend.Api/Backend.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .

ENV ASPNETCORE_URLS=http://+:5858
EXPOSE 5858

ENTRYPOINT ["dotnet", "PcAccessControl.Backend.dll"]
