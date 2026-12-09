FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

# Restore first, so a code change does not download every package again
COPY TuitionCoaching.sln ./
COPY src/TuitionCoaching.Domain/*.csproj src/TuitionCoaching.Domain/
COPY src/TuitionCoaching.Application/*.csproj src/TuitionCoaching.Application/
COPY src/TuitionCoaching.Infrastructure/*.csproj src/TuitionCoaching.Infrastructure/
COPY src/TuitionCoaching.API/*.csproj src/TuitionCoaching.API/
RUN dotnet restore src/TuitionCoaching.API/TuitionCoaching.API.csproj

COPY src ./src
RUN dotnet publish src/TuitionCoaching.API/TuitionCoaching.API.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app

# QuestPDF (PDF receipts and exports) needs the font library
RUN apt-get update && apt-get install -y --no-install-recommends libfontconfig1 \
    && rm -rf /var/lib/apt/lists/*

# Uploaded photos live here: mount a volume on it
RUN mkdir -p /data/photos && chown -R $APP_UID:$APP_UID /data

COPY --from=build /app/publish ./

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

# Not root
USER $APP_UID
ENTRYPOINT ["dotnet", "TuitionCoaching.API.dll"]