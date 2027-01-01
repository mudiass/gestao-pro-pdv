# GestãoPro

> Plataforma modular de operação comercial local e distribuída, baseada em .NET 10, WPF e PostgreSQL/SQLite.

[![CI](../../actions/workflows/ci.yml/badge.svg)](../../actions/workflows/ci.yml)

## Sumário interativo

<details open>
<summary><strong>1. Visão geral</strong></summary>

O GestãoPro atende o ciclo operacional de uma loja:

1. autenticação com perfis;
2. catálogo, estoque e clientes;
3. abertura de caixa e vendas;
4. pagamentos divididos e cancelamentos;
5. dashboard, relatórios e auditoria;
6. backup, restauração e observabilidade.

</details>

<details>
<summary><strong>2. Arquitetura</strong></summary>

```mermaid
flowchart LR
    WPF["Desktop WPF"] -->|HTTPS + cookie + CSRF| API["ASP.NET Core API"]
    WPF -->|Modo legado| SQLite["SQLite local"]
    API --> PG["PostgreSQL por loja"]
    API --> ACC["Contas e sessões"]
    API --> AUD["Auditoria"]
```

### Projetos

| Projeto | Responsabilidade |
|---|---|
| `GestaoPro.Core` | Entidades e modelo de domínio |
| `GestaoPro.Application` | Casos de uso e contratos de persistência |
| `GestaoPro.Infrastructure` | SQLite, EF Core, PostgreSQL e contas |
| `GestaoPro.Api` | API autenticada e comercial |
| `GestaoPro.Desktop` | Interface WPF |
| `GestaoPro.Contracts` | Contratos compartilhados |
| `GestaoPro.PostgresMigrations` | Histórico dedicado das migrations PostgreSQL |

</details>

<details>
<summary><strong>3. Modos de execução</strong></summary>

### Modo local

Não configure `GESTAOPRO_API_URL`. O Desktop usa SQLite em `%LOCALAPPDATA%\GestaoPro\Stores\<store-id>.db` e `account.json` em `%LOCALAPPDATA%\GestaoPro`.

### Modo centralizado

```powershell
$env:GESTAOPRO_API_URL = "https://localhost:7080"
$env:GESTAOPRO_BOOTSTRAP_KEY = "<chave externa com pelo menos 32 bytes>"
dotnet run --project .\src\GestaoPro.Desktop\GestaoPro.Desktop.csproj
```

No modo centralizado:

- login, cadastro inicial, usuários e perfil passam pela API;
- dados comerciais passam pelo adaptador HTTP;
- cookies são `Secure`, `HttpOnly` e `SameSite=Strict`;
- mutações exigem `X-CSRF-TOKEN`;
- operações comerciais exigem um banco PostgreSQL isolado por loja.

</details>

<details>
<summary><strong>4. Segurança</strong></summary>

| Controle | Implementação |
|---|---|
| Senhas | PBKDF2-SHA256, 310000 iterações |
| Sessão | Cookie, máximo 24 horas, sem renovação |
| Bloqueio | 5 falhas bloqueiam por 29 minutos |
| Recuperação | Chave de 24 horas, uma tentativa por conta com bloqueio compartilhado |
| CSRF | Token obrigatório nas mutações |
| Autorização | Administrador ou Operador por recurso |
| Auditoria | Operação, entidade, motivo e registro temporal |
| Correlação | Header `X-Correlation-ID` respeitado e devolvido |

Nunca distribua `GESTAOPRO_BOOTSTRAP_KEY`, senhas, cookies ou arquivos de backup em texto, logs ou commits.

</details>

<details>
<summary><strong>5. API</strong></summary>

### Autenticação

- `GET /api/v1/auth/csrf`
- `POST /api/v1/auth/bootstrap`
- `POST /api/v1/auth/login`
- `POST /api/v1/auth/password/reset`
- `GET /api/v1/auth/me`
- `POST /api/v1/auth/logout`
- `GET/POST /api/v1/auth/users`
- `PATCH /api/v1/auth/users/{id}/active`

### Comércio

- Categorias: `/api/v1/categories`
- Produtos e estoque: `/api/v1/products`, `/api/v1/inventory`
- Clientes: `/api/v1/customers`
- Caixa: `/api/v1/cash/sessions`
- Vendas: `/api/v1/sales`
- Dashboard e relatórios: `/api/v1/dashboard`, `/api/v1/reports/*`
- Auditoria: `/api/v1/audit`

Toda criação de venda exige `Idempotency-Key`. Repetições idênticas são replay; reutilização com conteúdo diferente gera `409 Conflict`.

### Prontidão

- `GET /health` retorna `200` somente com acesso ao banco.

</details>

<details>
<summary><strong>6. Configuração da API</strong></summary>

```powershell
$env:ConnectionStrings__GestaoPro = "Host=localhost;Port=5432;Database=gestaopro;Username=gestaopro;Password=<secret>"
$env:Authentication__BootstrapKey = "<chave externa com pelo menos 32 bytes>"
$env:ASPNETCORE_URLS = "https://localhost:7080"
dotnet run --project .\src\GestaoPro.Api\GestaoPro.Api.csproj
```

Use HTTPS em todos os ambientes. Remova a chave de bootstrap após criar o administrador inicial.

</details>

<details>
<summary><strong>7. PostgreSQL e migrations</strong></summary>

As migrations devem ser aplicadas explicitamente.

```powershell
$env:GESTAOPRO_POSTGRES_MIGRATIONS_CONNECTION = "Host=localhost;Database=gestaopro;Username=gestaopro;Password=<secret>"

dotnet ef migrations add <Nome> `
  --project .\src\GestaoPro.PostgresMigrations\GestaoPro.PostgresMigrations.csproj `
  --startup-project .\src\GestaoPro.PostgresMigrations\GestaoPro.PostgresMigrations.csproj `
  --context GestaoPro.Infrastructure.Persistence.PostgresStoreDbContext

dotnet ef database update `
  --project .\src\GestaoPro.PostgresMigrations\GestaoPro.PostgresMigrations.csproj `
  --startup-project .\src\GestaoPro.PostgresMigrations\GestaoPro.PostgresMigrations.csproj `
  --context GestaoPro.Infrastructure.Persistence.PostgresStoreDbContext
```

Use uma instância ou banco isolado por loja. A API rejeita contas de mais de uma loja no mesmo banco.

</details>

<details>
<summary><strong>8. Backup e restauração PostgreSQL</strong></summary>

Instale `pg_dump` e `pg_restore` no servidor da API e configure opcionalmente `GESTAOPRO_PG_BIN_DIR`.

- `POST /api/v1/administration/backup` cria um arquivo customizado PostgreSQL.
- `POST /api/v1/administration/restore` cria automaticamente uma cópia pré-restauração no servidor e depois restaura o arquivo enviado.
- Ambas as operações exigem perfil Administrador e CSRF.

Teste uma restauração em ambiente separado antes de usar em produção. Defina RPO, RTO, retenção, criptografia e política de cópia externa.

</details>

<details>
<summary><strong>9. PDV e pagamentos</strong></summary>

- Configure leitores USB HID como teclado e retorne Enter após a leitura.
- F2: busca; F3: adicionar; Delete: remover; F4: concluir; Esc: limpar.
- Dinheiro, cartão e PIX são registrados informativamente.
- Cartão e PIX não são confirmados automaticamente.
- A baixa de estoque é validada durante a venda e protegida contra concorrência.

</details>

<details>
<summary><strong>10. Qualidade e validação</strong></summary>

```powershell
dotnet test .\GestaoPro.sln -c Release
```

Para PostgreSQL real:

```powershell
$env:GESTAOPRO_POSTGRES_TEST_CONNECTION = "Host=localhost;Port=5432;Database=postgres;Username=postgres;Password=<secret>"
dotnet test .\tests\GestaoPro.IntegrationTests\GestaoPro.IntegrationTests.csproj -c Release --filter FullyQualifiedName~PostgresMigrationsTests
```

O CI possui jobs de testes Windows e integração PostgreSQL. Várias verificações continuam dependentes de infraestrutura real: terminal concorrente, restauração, instalação limpa e publicação.

</details>

<details>
<summary><strong>11. Publicação</strong></summary>

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\publish-windows.ps1
```

Saída: `artifacts\GestaoPro-win-x64`.

Para criar o instalador, instale o Inno Setup e compile `installer\GestaoPro.iss`. Atualize antes da distribuição: versão, publisher, identidade visual, licença, suporte e assinatura.

</details>

<details>
<summary><strong>12. Critérios de prontidão comercial</strong></summary>

- [ ] PostgreSQL aplicado e testado em servidor real;
- [ ] dois ou mais terminais testados simultaneamente;
- [ ] backup/restauração testados em ambiente separado;
- [ ] RPO/RTO e retenção aprovados;
- [ ] HTTPS e secret manager configurados;
- [ ] instalador testado em máquina limpa;
- [ ] atualização testada em versão anterior;
- [ ] assinatura digital instalada;
- [ ] suporte e canal de atendimento definidos;
- [ ] licença, preço e política de atualização aprovados;
- [ ] avaliação fiscal feita por profissional contábil.

</details>

## Limitações explicitamente fora do núcleo atual

- NFC-e/NF-e e cálculo tributário;
- integração automática com adquirente ou banco;
- sincronização entre lojas distintas;
- painel web ou aplicativo mobile;
- criptografia transparente dos arquivos SQLite ou backups;
- substituição de orientação fiscal ou contábil.
