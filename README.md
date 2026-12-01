# tasky-api

API de **TASKY**, una plataforma SaaS de gestión de proyectos y tareas. El frontend vive en el repositorio `tasky-web`.

## Stack

- .NET 10 (LTS) y ASP.NET Core Web API
- EF Core + PostgreSQL
- ASP.NET Core Identity + JWT
- SignalR para notificaciones en tiempo real
- Serilog, FluentValidation
- xUnit + Testcontainers
- Docker Compose para el entorno local

## Flujo de trabajo

- `main`: solo recibe merges desde `develop` al publicar.
- `develop`: rama de integración; las PRs apuntan aquí.
- `feature/*`: una rama por funcionalidad, creada desde `develop`.
- Commits con [Conventional Commits](https://www.conventionalcommits.org/) en inglés.

## Estructura

```
src/
  Tasky.Domain          Entidades y reglas de negocio (sin dependencias)
  Tasky.Application     Casos de uso (depende de Domain)
  Tasky.Infrastructure  EF Core + PostgreSQL (depende de Application)
  Tasky.Api             ASP.NET Core Web API (punto de entrada)
tests/
  Tasky.Api.Tests       Tests de integración (xUnit)
```

## Requisitos

- [.NET SDK 10](https://dotnet.microsoft.com/download)
- [Docker](https://www.docker.com/) (para PostgreSQL)

## Cómo ejecutarla

```bash
# 1. Base de datos
docker compose up -d db

# 2. API en http://localhost:5080
dotnet run --project src/Tasky.Api
```

- `GET /health/live`: la API responde.
- `GET /health`: además comprueba la conexión a PostgreSQL.
- `GET /openapi/v1.json`: contrato OpenAPI (solo en Development).

Para levantar todo en contenedores: `docker compose up --build`.

## Autenticación

Endpoints bajo `/api/auth`: `register`, `login`, `refresh`, `logout`, `me`, `forgot-password` y `reset-password` (ver `specs/001-autenticacion.md`). Access token JWT de 15 minutos y refresh token rotativo en la cookie HttpOnly `tasky_refresh`.

Configuración (nunca versiones la clave):

```bash
dotnet user-secrets set "Jwt:SigningKey" "<mínimo 32 caracteres>" --project src/Tasky.Api
```

| Variable | Descripción |
|---|---|
| `Jwt__SigningKey` | Clave HS256 (≥ 32 bytes). Obligatoria; con Docker Compose se toma de `JWT_SIGNING_KEY`. |
| `Jwt__Issuer`, `Jwt__Audience`, `Jwt__AccessTokenMinutes`, `Jwt__RefreshTokenDays` | Opcionales (ver `appsettings.json`). |
| `Email__Host`, `Email__Port`, `Email__From` | SMTP para el correo de recuperación. |
| `Web__BaseUrl` | URL de tasky-web para el enlace de recuperación. |

En desarrollo, `docker compose up -d db mailpit` levanta PostgreSQL y Mailpit (SMTP 1025, correos en http://localhost:8025). Las migraciones se aplican solas solo en `Development`.

## Tests

```bash
dotnet test
```

## Configuración

Las opciones viven en `src/Tasky.Api/appsettings.json` y se sobrescriben con variables de entorno
(por ejemplo `ConnectionStrings__Postgres` o `Cors__AllowedOrigins__0`). El frontend (`tasky-web`)
corre en `http://localhost:5173`, que ya está permitido por CORS.
