# ALNoor API production image (PRD section 22). Build context: the backend folder.
#   docker build -t alnoor-api:<commit> backend
# Built on the server itself (Oracle A1 is arm64), so no cross-compiling and no image registry are needed.
# The image holds no secrets: all settings come from environment variables at run time.

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src
# global.json is left out on purpose: it pins the developer SDK band (10.0.4xx); the image ships its own 10.0 SDK.
# .editorconfig marks EF Core migrations as generated code (no analyzer errors), exactly as in local and CI builds.
COPY .editorconfig Directory.Build.props Directory.Packages.props dotnet-tools.json ./
COPY src/ALNoor.Api/ALNoor.Api.csproj src/ALNoor.Api/
RUN dotnet restore src/ALNoor.Api/ALNoor.Api.csproj && dotnet tool restore
COPY src/ src/
RUN dotnet publish src/ALNoor.Api --configuration Release --no-restore --output /out /p:UseAppHost=false
# EF Core migration bundle (PRD 22.3): applies pending migrations, run as a separate step before the new API starts.
# Making the bundle needs *a* connection string to create the DbContext, but it never connects. The placeholder is
# not stored in the bundle: when it runs, it reads ConnectionStrings__Default from the container environment.
RUN ConnectionStrings__Default="Host=placeholder-not-used" \
    dotnet ef migrations bundle --project src/ALNoor.Api --configuration Release --output /out/efbundle --force

# "chiseled-extra": no shell or package manager, runs as a non-root user, and includes the time-zone data
# (class schedules use IANA zones such as Asia/Kolkata) and ICU.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra AS final
WORKDIR /app
COPY --from=build /out ./
# Workstation GC keeps memory use low on the small server. The migration bundle unpacks itself into /tmp
# because the root filesystem is read-only in production.
ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_gcServer=0 \
    DOTNET_BUNDLE_EXTRACT_BASE_DIR=/tmp
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "ALNoor.Api.dll"]
