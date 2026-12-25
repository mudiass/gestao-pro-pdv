# GestãoPro

Sistema desktop para gestão de pequenos negócios. A versão atualmente utilizável opera em um único PC com SQLite local e inclui cadastro e login local, perfis de administrador e operador, catálogo com categorias, leitura de código de barras no PDV, vendas com pagamentos divididos e descontos configuráveis, caixa, clientes, relatórios CSV, auditoria, configurações do negócio e backup/restauração do banco operacional.

A operação em rede com vários terminais e PostgreSQL é a arquitetura-alvo aprovada e está em implementação incremental. A API tem autenticação central e armazenamento PostgreSQL; agora também expõe o primeiro conjunto de operações comerciais para catálogo e estoque. Vendas, clientes, caixa, relatórios, auditoria e a integração do Desktop ainda não estão disponíveis pela API, portanto o sistema ainda não está pronto para uso multi-terminal.

As migrations do PostgreSQL ficam no projeto separado `GestaoPro.PostgresMigrations`; as migrations locais SQLite ficam em `GestaoPro.Infrastructure`. A migration do PostgreSQL **não é aplicada automaticamente**. Para gerar uma nova migration, defina `GESTAOPRO_POSTGRES_MIGRATIONS_CONNECTION` e rode:

```powershell
dotnet ef migrations add <Nome> --project .\src\GestaoPro.PostgresMigrations\GestaoPro.PostgresMigrations.csproj --startup-project .\src\GestaoPro.PostgresMigrations\GestaoPro.PostgresMigrations.csproj --context GestaoPro.Infrastructure.Persistence.PostgresStoreDbContext
```

Depois de revisar o SQL gerado, aplique explicitamente ao banco de destino:

```powershell
dotnet ef database update --project .\src\GestaoPro.PostgresMigrations\GestaoPro.PostgresMigrations.csproj --startup-project .\src\GestaoPro.PostgresMigrations\GestaoPro.PostgresMigrations.csproj --context GestaoPro.Infrastructure.Persistence.PostgresStoreDbContext
```

Para executar a API, configure `ConnectionStrings__GestaoPro` com a conexão do PostgreSQL e `Authentication__BootstrapKey` com um segredo aleatório de pelo menos 32 bytes mantido fora do código (por exemplo, em um secret manager ou variável de ambiente). A API falha ao iniciar sem a conexão. A chave de bootstrap permite criar **um único** administrador inicial; depois do provisionamento, remova a variável. Não exponha a API sem HTTPS.

O fluxo autenticado fica em `/api/v1/auth`: obtenha um token antifalsificação em `GET /csrf`, envie-o no header `X-CSRF-TOKEN` em requisições mutáveis, use `POST /bootstrap` uma única vez (header `X-Bootstrap-Key`), `POST /login`, `POST /password/reset`, `GET /me`, `POST /logout` e as rotas administrativas `/users`. A sessão é cookie `Secure`, `HttpOnly`, `SameSite=Strict`, com validade máxima de 24 horas; login bloqueia após 5 falhas por 29 minutos. Rotas administrativas exigem o perfil Administrador; sessão revogada ou usuário inativo é invalidado no servidor.

A API comercial inicial oferece `GET/POST /api/v1/categories`, `GET/POST/PUT /api/v1/products`, `PATCH /api/v1/products/{id}/active`, `GET /api/v1/inventory/products/{id}/movements` e `POST /api/v1/inventory/products/{id}/adjustments`. As consultas de produtos e movimentos são paginadas (máximo de 100 itens por página); o custo do produto não é retornado ao Operador. Para evitar cruzamento de dados, esta etapa exige um banco PostgreSQL isolado por loja. A migration e o armazenamento ainda não foram validados contra um servidor PostgreSQL real.

## Requisitos e execução

- Windows 10/11 x64.
- Os projetos estão direcionados ao .NET 10 LTS. O arquivo `global.json` seleciona o SDK estável da linha 10; instale o SDK .NET 10 antes de compilar ou executar.
- Para executar pelo código-fonte, instale o SDK indicado no projeto e rode:

```powershell
dotnet run --project .\src\GestaoPro.Desktop\GestaoPro.Desktop.csproj
```

O banco operacional SQLite é criado automaticamente e atualizado por migrations do EF Core. Cada negócio usa um arquivo separado em `%LOCALAPPDATA%\GestaoPro\Stores\<id-do-negocio>.db`. O arquivo `account.json`, com os hashes de senha e de recuperação, fica em `%LOCALAPPDATA%\GestaoPro\account.json`.

## Dados, segurança e recuperação

- Produtos, categorias, estoque e histórico, clientes, sessões e movimentos de caixa, vendas, pagamentos e registros de auditoria são persistidos localmente.
- Operadores podem registrar vendas, consultar produtos e cadastrar clientes; operações administrativas, como alterar catálogo, ajustar estoque, configurar descontos, gerenciar usuários e restaurar backups, exigem perfil de administrador.
- O fechamento de caixa registra valores esperado, contado e a diferença. Vendas podem ser canceladas pelo administrador durante a sessão em que foram registradas, com motivo e reposição do estoque.
- A aplicação não envia esses dados para a nuvem. Contas no mesmo computador usam arquivos SQLite independentes.
- Faça backups regulares em Configurações e mantenha uma cópia em outro dispositivo. O backup da tela Configurações cobre o banco operacional do negócio, não o arquivo de contas.
- A senha e a chave de recuperação são armazenadas como hashes. A chave de recuperação é exibida no cadastro e, para contas antigas, no primeiro login após esta atualização. Guarde-a fora do computador; ela é rotacionada após uma redefinição de senha.
- O backup deve ser restaurado somente na conta/negócio correspondente. A restauração substitui o banco operacional atual e exige confirmação.
- O SQLite e os arquivos de backup não são criptografados. Proteja o computador e as cópias com os recursos de segurança do Windows e restrinja o acesso a eles; a proteção de dados em repouso precisa de uma revisão própria antes de uso comercial amplo.

## PDV: leitor e pagamentos

- O leitor de mão deve estar configurado como teclado (USB HID/keyboard wedge) e enviar Enter depois de cada leitura. Cadastre o código de barras no produto. No PDV, o campo de leitura recebe o foco; ao escanear, o item é localizado e adicionado ao carrinho, respeitando o estoque.
- No PDV, F2 foca a busca, F3 adiciona o produto selecionado, Delete remove o item selecionado, F4 tenta concluir a venda e Esc limpa a busca ou o código lido. Delete não remove itens enquanto um campo de texto ou lista suspensa estiver em edição.
- O PDV registra Dinheiro, Cartão de crédito e PIX. Cartão de crédito é cobrado na maquininha externa; PIX é verificado no aplicativo bancário. O atendente deve confirmar a aprovação/recebimento antes de concluir a venda.
- Não há integração automática com nenhuma maquininha ou provedor de pagamentos. O sistema não envia cobranças nem recebe confirmações externas; ele apenas registra o meio de pagamento informado pelo atendente.

## Limitações comerciais atuais

- O sistema não emite NFC-e/NF-e, não calcula tributos e não substitui orientação contábil.
- Não há sincronização entre computadores, acesso remoto ou painel web/mobile.
- Antes de vender, faça testes de instalação e restauração em um Windows limpo, defina suporte, canal de atendimento, política de atualização, licença de uso, preço final e requisitos de backup.
- Ainda falta validar a publicação em máquina limpa e decidir a estratégia de assinatura digital. O instalador abaixo é um ponto de partida, não um pacote assinado nem uma declaração de prontidão comercial.

## Publicação e instalador Windows

Gere os binários autocontidos:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\publish-windows.ps1
```

Isso publica em `artifacts\GestaoPro-win-x64`. Para gerar um instalador, instale o Inno Setup e compile `installer\GestaoPro.iss` depois da publicação. O instalador mantém os dados do usuário em `%LOCALAPPDATA%` e não os remove ao desinstalar. Atualize versão, publicador, identidade visual, licença e informações de suporte antes de distribuir.



