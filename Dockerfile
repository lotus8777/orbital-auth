FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY OrbitalAuth.slnx ./
COPY src/OrbitalAuth.Web/OrbitalAuth.Web.csproj src/OrbitalAuth.Web/
RUN dotnet restore src/OrbitalAuth.Web/OrbitalAuth.Web.csproj

COPY src/ src/
RUN dotnet publish src/OrbitalAuth.Web/OrbitalAuth.Web.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
ENV ASPNETCORE_ENVIRONMENT=Production \
    HOST=0.0.0.0 \
    PORT=3090 \
    DATA_DIR=/app/data

COPY --from=build /app/publish ./
RUN mkdir -p /app/data
EXPOSE 3090
ENTRYPOINT ["dotnet", "OrbitalAuth.Web.dll"]
