# The image of PEMS.Web, for a developer (docker-compose.yml), for UAT and for a client (docs/deployment/DOCKER_INSTALL.md).
# The rules a client's image keeps are read by tools/release/docker_rules.py.

# ---- build
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# the project files first, so the packages are fetched again only when one of them changed
COPY PEMS.Domain/*.csproj PEMS.Domain/
COPY PEMS.Application/*.csproj PEMS.Application/
COPY PEMS.Persistence/*.csproj PEMS.Persistence/
COPY PEMS.Migrations/*.csproj PEMS.Migrations/
COPY PEMS.Infrastructure/*.csproj PEMS.Infrastructure/
COPY PEMS.AI/*.csproj PEMS.AI/
COPY PEMS.Shared/*.csproj PEMS.Shared/
COPY PEMS.Licensing/*.csproj PEMS.Licensing/
COPY PEMS.UI.Abstractions/*.csproj PEMS.UI.Abstractions/
COPY PEMS.UI/*.csproj PEMS.UI/
COPY PEMS.Web/*.csproj PEMS.Web/
COPY PEMS.Tests/*.csproj PEMS.Tests/
COPY *.slnx ./
RUN dotnet restore PEMS.Web/PEMS.Web.csproj

COPY . .

# .git is not in the build context: whoever builds gives the commit and its date. RELEASE=true is a version for a client: it always checks its licence.
ARG SOURCE_COMMIT=
ARG BUILD_DATE=
ARG RELEASE=false
RUN dotnet publish PEMS.Web/PEMS.Web.csproj -c Release -o /app/publish --no-restore \
        -p:SourceCommit=$SOURCE_COMMIT -p:BuildDate=$BUILD_DATE -p:PemsRelease=$RELEASE
# The settings without secrets; PEMS_ENV chooses one at the start. A client gets only the general ones. No secrets file is in the build context.
RUN mkdir -p /app/publish/env \
    && if [ "$RELEASE" = true ]; then cp env/production.env /app/publish/env/; else cp env/*.env /app/publish/env/; fi \
    && cp THIRD-PARTY-NOTICES.txt /app/publish/

# ---- the program
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app

# reads scanned pages (PEMS.AI)
RUN apt-get update \
    && apt-get install -y --no-install-recommends tesseract-ocr tesseract-ocr-eng tesseract-ocr-fas \
    && rm -rf /var/lib/apt/lists/*

COPY --from=build /app/publish .

# The OCR library looks for its parts in /app/x64 under the names they have on Windows (the same links as deploy/docker/Dockerfile.release).
# The program files belong to root; the account of the program writes only into the folders made here.
RUN L=/usr/lib/x86_64-linux-gnu && mkdir -p x64 \
    && ln -sfn $L/liblept.so.5 x64/libleptonica-1.82.0.so \
    && ln -sfn $L/libtesseract.so.5 x64/libtesseract50.so \
    && ln -sfn $L/libdl.so.2 $L/libdl.so \
    && install -d -o app -g app /data /var/lib/pems/seal logs filestore break-glass App_Data wwwroot/uploads

ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    OCR__TessDataPath=/usr/share/tesseract-ocr/5/tessdata
EXPOSE 8080

# the account "app" of the base image, number 1654
USER app

# Healthy = the program is open. The image has no curl. A start that brings the database to a new version may take long.
HEALTHCHECK --interval=30s --timeout=5s --retries=3 --start-period=15m \
    CMD ["bash", "-c", "exec 3<>/dev/tcp/127.0.0.1/8080 && printf 'GET /health/ready HTTP/1.0\\r\\nHost: localhost\\r\\n\\r\\n' >&3 && head -n1 <&3 | grep -q ' 200 '"]

ENTRYPOINT ["dotnet", "PEMS.Web.dll"]
