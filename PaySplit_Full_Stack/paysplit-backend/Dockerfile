# Build
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/PaySplit.Api/PaySplit.Api.csproj src/PaySplit.Api/
RUN dotnet restore src/PaySplit.Api/PaySplit.Api.csproj
COPY src/ src/
RUN dotnet publish src/PaySplit.Api/PaySplit.Api.csproj -c Release -o /app --no-restore

# Run
FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
# QuestPDF needs fontconfig; tzdata gives us Africa/Lagos.
RUN apt-get update && apt-get install -y --no-install-recommends libfontconfig1 tzdata && rm -rf /var/lib/apt/lists/*
COPY --from=build /app .
# SQLite file + Data Protection keys live here. Mount a persistent volume on /app/data.
RUN mkdir -p /app/data && chown -R app:app /app/data
USER app
ENV ASPNETCORE_URLS=http://+:8080 \
    App__DataDirectory=/app/data
EXPOSE 8080
ENTRYPOINT ["dotnet", "PaySplit.Api.dll"]
