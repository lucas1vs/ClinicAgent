# Build
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Restaura primeiro só com os .csproj para aproveitar o cache das camadas.
COPY src/ClinicAgent.Domain/ClinicAgent.Domain.csproj src/ClinicAgent.Domain/
COPY src/ClinicAgent.Application/ClinicAgent.Application.csproj src/ClinicAgent.Application/
COPY src/ClinicAgent.Infrastructure/ClinicAgent.Infrastructure.csproj src/ClinicAgent.Infrastructure/
COPY src/ClinicAgent.API/ClinicAgent.API.csproj src/ClinicAgent.API/
RUN dotnet restore src/ClinicAgent.API/ClinicAgent.API.csproj

COPY src/ src/
RUN dotnet publish src/ClinicAgent.API/ClinicAgent.API.csproj -c Release -o /app/publish --no-restore

# Runtime
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

USER $APP_UID
ENTRYPOINT ["dotnet", "ClinicAgent.API.dll"]
