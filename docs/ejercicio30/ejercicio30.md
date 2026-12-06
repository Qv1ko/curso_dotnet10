# Pipeline de integración y publicación del microservicio de Pedidos: resolución

## Tareas 1 y 2. Workflow reescrito (`.github/workflows/ci.yml`, sin el bloque `on`)

```yaml
permissions:
  contents: read

jobs:
  ci:
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@v7
      - uses: actions/setup-dotnet@v6
        with:
          dotnet-version: "10.0.x"
      - name: Restaurar con ficheros de bloqueo
        run: dotnet restore Pedidos.slnx --locked-mode
      - name: Compilar la solución
        run: dotnet build Pedidos.slnx --configuration Release --no-restore -warnaserror
      - name: Pruebas con TRX y cobertura
        run: >
          dotnet test Pedidos.slnx --configuration Release --no-build
          --logger "trx" --collect:"XPlat Code Coverage"
          --results-directory ./TestResults

  publish:
    needs: ci
    if: github.event_name == 'push' && github.ref == 'refs/heads/main'
    runs-on: ubuntu-latest
    permissions:
      contents: read
      id-token: write
    steps:
      - uses: actions/checkout@v7
        with:
          fetch-depth: 0
      - uses: gittools/actions/gitversion/setup@v4
        with:
          versionSpec: "6.8.x"
      - name: Calcular versión
        id: gitversion
        uses: gittools/actions/gitversion/execute@v4
      - uses: azure/login@v3
        with:
          client-id: ${{ secrets.AZURE_CLIENT_ID }}
          tenant-id: ${{ secrets.AZURE_TENANT_ID }}
          subscription-id: ${{ secrets.AZURE_SUBSCRIPTION_ID }}
      - name: Iniciar sesión en el ACR
        run: az acr login --name miregistro
      - uses: docker/setup-buildx-action@v4
      - uses: docker/build-push-action@v7
        with:
          context: .
          file: src/Pedidos.Api/Dockerfile
          push: true
          tags: |
            miregistro.azurecr.io/pedidos:${{ steps.gitversion.outputs.semVer }}
            miregistro.azurecr.io/pedidos:${{ github.sha }}
          build-args: APP_VERSION=${{ steps.gitversion.outputs.semVer }}
```

Notas:

- El proyecto de pruebas debe referenciar `coverlet.collector` para que `XPlat Code Coverage` genere la cobertura.
- Los permisos globales son solo de lectura. El permiso `id-token: write` se concede únicamente al job `publish`, que es el que se autentica contra Azure.

## Tarea 3. Dockerfile: líneas cambiadas en la etapa de compilación

```dockerfile
ARG APP_VERSION=0.0.0
RUN dotnet publish "src/Pedidos.Api/Pedidos.Api.csproj" -c Release --no-restore -o /app/publish /p:UseAppHost=false /p:Version=${APP_VERSION}
```

El `ARG` se declara dentro de la etapa `build` y después de `COPY . .`, para que un cambio de versión no invalide la capa del `restore`. La propiedad `Version` hace que el SDK escriba la versión en los ensamblados.

## Tarea 4. Por qué falla el workflow actual

- **(a) Pruebas:** el workflow compila solo `Pedidos.Api.csproj`, así que el proyecto de pruebas nunca se compila y `dotnet test --no-build` no encuentra sus binarios de Release.
- **(b) Versión:** `actions/checkout` hace por defecto un clon superficial (`fetch-depth: 1`) sin historial ni etiquetas, y GitVersion necesita recorrerlos para calcular la versión.
