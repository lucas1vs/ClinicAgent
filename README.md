# ClinicAgent

Automação do agendamento e do gerenciamento de consultas em clínicas e consultórios, pelo WhatsApp, usando inteligência artificial.

> 🚧 **Projeto em desenvolvimento.** O backend de agendamento está pronto e testado: regras da agenda, cadastro de pacientes com confirmação de e-mail e integração com o Google Agenda. As ferramentas que a IA vai usar já existem; o agente conversacional (IA local com Ollama) está em construção. O WhatsApp entra quando houver uma clínica contratante.

## Ideia do projeto

Muitas clínicas dependem de uma pessoa respondendo mensagens o dia todo para marcar, remarcar e cancelar consultas. O ClinicAgent propõe outro fluxo:

1. O paciente (ou um familiar autorizado) envia uma mensagem.
2. A IA **interpreta a mensagem** e escolhe a ação (marcar, remarcar, cancelar, consultar) e os parâmetros.
3. O **sistema aplica as regras de negócio** e é ele quem efetivamente cria ou altera o agendamento, não a IA.
4. A agenda é sincronizada com o Google Agenda.

Essa separação é proposital: a IA entende a linguagem, e as regras ficam em código, testáveis e previsíveis.

## Estado atual

| Pronto | Em construção | Roadmap |
|--------|---------------|---------|
| Regras de agendamento: reserva de 30 min, confirmação, remarcação, cancelamento, antecedência mínima de 5 h, máxima de 30 dias, prazo de 4 h para alterar, 2 remarcações por dia | Ferramentas do assistente de IA (`SchedulingTools`): prontas e testadas, ainda sem o agente que as chama | Agente conversacional com IA local (Ollama, via Microsoft.Extensions.AI) |
| Bloqueios de agenda pela clínica, com cancelamento das consultas do período | | Interface de chat para demonstração |
| Cadastro de paciente com confirmação de e-mail (OTP), dependentes menores, autorização de contatos | | Envio real de lembretes e avisos ao paciente (hoje vão para o log) |
| CPF protegido (HMAC para busca, AES-GCM para guardar) | | Integração com o WhatsApp (Meta), quando houver clínica contratante |
| Google Agenda por profissional (OAuth): horários ocupados, evento ao confirmar, ajuste ao remarcar e cancelar | | |
| Rotinas automáticas: expiração de reservas, lembretes e sincronização com o Google | | |
| Docker Compose (API + SQL Server) e 240 testes automatizados | | |

## Destaques técnicos

- **Regras no domínio e nos casos de uso.** Antecedências, prazos e limites ficam em `Domain/Policies/SchedulingPolicy.cs`; as transições de estado da consulta e da autorização de contatos ficam dentro das entidades. As regras estão descritas em [`docs/regras-de-negocio.md`](docs/regras-de-negocio.md).
- **Reserva temporária.** A consulta nasce `Pending` e segura o horário por 30 minutos. Sem confirmação, uma rotina automática a marca como `Expired` e o horário volta a ficar livre. Um índice único no banco impede duas consultas ativas no mesmo horário do mesmo profissional.
- **Disponibilidade real.** Horário livre = expediente do profissional, menos bloqueios, menos consultas ativas, menos eventos do Google Agenda. Se o Google ficar fora do ar, marcar falha com 503 em vez de arriscar marcação dupla.
- **Dados sensíveis.** CPF guardado com AES-GCM e buscado por HMAC; código de verificação do e-mail com validade, limite de tentativas e de reenvios; acesso de cada profissional ao Google Agenda guardado criptografado.
- **Ferramentas para a IA (tool calling).** `Application/Assistant/SchedulingTools` expõe as ações de agendamento como métodos com descrição para o LLM. Cada ferramenta só chama um caso de uso existente; a identidade de quem conversa (`AssistantSession`, com clínica e contato) vem do servidor, nunca do LLM, e os ids que o LLM envia são conferidos contra a clínica da sessão.
- **Testes.** Domínio, casos de uso, infraestrutura (persistência com SQLite em memória) e integração da API com `WebApplicationFactory`.

## Autorização de contatos vinculados ao paciente

Um dos pontos centrais do domínio é permitir que familiares ou responsáveis gerenciem os agendamentos de um paciente com segurança.

A entidade `PatientContactAuthorization` controla esse vínculo como uma pequena máquina de estados, com as regras de transição protegidas dentro da própria entidade:

```
          ┌── Accept() ──▶ Authorized ── Revoke() ──▶ Revoked
Pending ──┤
          └── Reject() ──▶ Rejected
```

| Transição | De | Para |
|-----------|----|------|
| `Accept()` | Pending | Authorized |
| `Reject()` | Pending | Rejected |
| `Revoke()` | Authorized | Revoked |

Qualquer transição fora dessas regras lança `InvalidOperationException`, e as datas de resposta e de revogação são registradas em UTC.

## Tecnologias

- C# e .NET 10 (LTS), ASP.NET Core (Web API, Swagger)
- Entity Framework Core com SQL Server (migrations)
- FluentValidation
- Google Calendar API com OAuth 2.0 (Google.Apis.Auth)
- MailKit (envio de e-mail pelo Gmail)
- xUnit, SQLite em memória e `WebApplicationFactory` nos testes
- Docker e Docker Compose

## Arquitetura

O projeto é organizado em camadas (Clean Architecture):

```text
ClinicAgent/
├── src/
│   ├── ClinicAgent.Domain/          Entidades, enums, value objects e políticas da agenda
│   ├── ClinicAgent.Application/     Casos de uso, abstrações, validadores e ferramentas do assistente
│   ├── ClinicAgent.Infrastructure/  Persistência (EF Core), Google Agenda, e-mail, segurança e rotinas
│   └── ClinicAgent.API/             Endpoints, configuração e injeção de dependência
├── tests/
│   └── ClinicAgent.Tests/           Testes automatizados (xUnit)
├── docs/regras-de-negocio.md
├── docker-compose.yml
└── ClinicAgent.sln
```

| Projeto | Responsabilidade |
|---------|------------------|
| `ClinicAgent.Domain` | `Entities/`, `Enums/`, `ValueObjects/` (CPF) e `Policies/` (regras da agenda). As regras de transição de estado ficam dentro das entidades. |
| `ClinicAgent.Application` | `UseCases/<Funcionalidade>`, `Validators/`, `Services/Scheduling` (disponibilidade), `Abstractions/Persistence` (repositórios), `Abstractions/Services` (agenda, e-mail, CPF, notificações) e `Assistant/` (ferramentas do assistente de IA). |
| `ClinicAgent.Infrastructure` | `Persistence/` (contexto, configurações, migrations e repositórios), `Services/Calendar`, `Services/Email`, `Services/Security`, `Services/Notifications` e `BackgroundJobs/`. |
| `ClinicAgent.API` | `Controllers/`, `DTOs/<Funcionalidade>`, tratamento de erros e `Program.cs`. |
| `ClinicAgent.Tests` | `Unit/Domain`, `Unit/Application`, `Unit/Infrastructure` (SQLite em memória) e `Integration/Api`. |

### Entidades principais

`Clinic`, `Service`, `Professional`, `WorkingHours`, `ScheduleBlock`, `Patient`, `Contact`, `PatientContactAuthorization`, `EmailVerification`, `Appointment` e `GoogleCalendarConnection`.

### Limitações conhecidas

- **A API ainda não tem autenticação.** As rotas recebem os ids (inclusive o do contato) no corpo da requisição. Ela serve para desenvolvimento e demonstração, não para uso em produção.
- **Lembretes e avisos ao paciente ainda não são enviados:** a rotina gera o lembrete e o registra no log, até existir um canal (WhatsApp).
- **O agente de IA ainda não existe:** as ferramentas estão prontas e testadas, mas nenhuma rota conversa com um LLM.

## Como executar

### Pré-requisitos

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- SQL Server (local ou pelo Docker, veja abaixo)
- Ferramenta do EF Core: `dotnet tool install --global dotnet-ef`

### Rodando com Docker (mais fácil)

Precisa só do [Docker Desktop](https://www.docker.com/products/docker-desktop/) aberto. Já vem tudo configurado
para desenvolvimento (senha do banco e chaves de teste); para trocar, copie `.env.example` para `.env`.

**Opção 1: API pelo Visual Studio, banco no Docker**

```bash
docker compose up -d sqlserver
```

Depois abra `ClinicAgent.sln` no Visual Studio e rode o projeto `ClinicAgent.API` (perfil `http`).
O `appsettings.Development.json` já aponta para o SQL do Docker
(`Server=localhost,1434;Database=ClinicAgentDb;User Id=sa;Password=ClinicAgent.Dev123`),
a API cria o banco sozinha e o Swagger abre no navegador.

**Opção 2: tudo no Docker**

```bash
docker compose up -d --build
```

Swagger em http://localhost:8080/swagger.

Sem Gmail configurado, o código do OTP aparece no log (janela de saída do VS ou `docker logs clinicagent-api`).
Para parar: `docker compose down` (os dados ficam no volume; `docker compose down -v` apaga tudo).

Para conectar no banco pelo SSMS ou Azure Data Studio: servidor `localhost,1434`, usuário `sa`,
senha `ClinicAgent.Dev123`, marcando "Trust server certificate".

### Passo a passo (sem Docker)

1. Clone o repositório:

   ```bash
   git clone https://github.com/lucas1vs/ClinicAgent.git
   cd ClinicAgent
   ```

2. Ajuste a connection string em `src/ClinicAgent.API/appsettings.json` para o seu SQL Server.

3. Configure os segredos (ficam fora do repositório, com `dotnet user-secrets`):

   ```bash
   cd src/ClinicAgent.API
   # Chave do HMAC dos códigos de verificação (texto com pelo menos 32 caracteres)
   dotnet user-secrets set "Security:VerificationCodeSecret" "$(openssl rand -base64 48)"
   # Chaves do CPF: HMAC para busca e AES-GCM para guardar o número (32 bytes em Base64)
   dotnet user-secrets set "Security:CpfHmacKey" "$(openssl rand -base64 32)"
   dotnet user-secrets set "Security:CpfEncryptionKey" "$(openssl rand -base64 32)"
   # Criptografia do acesso de cada clínica ao Google Agenda (32 bytes em Base64)
   dotnet user-secrets set "Security:TokenEncryptionKey" "$(openssl rand -base64 32)"
   # Envio do código por e-mail (Gmail com senha de app). Sem isso, em desenvolvimento
   # o código aparece no log da aplicação em vez de ir por e-mail.
   dotnet user-secrets set "Email:GmailAddress" "seu-email@gmail.com"
   dotnet user-secrets set "Email:GmailAppPassword" "xxxx xxxx xxxx xxxx"
   dotnet user-secrets set "Email:SenderName" "Nome da Clínica"
   cd ../..
   ```

   Não troque as chaves do CPF depois de cadastrar pacientes: sem a chave antiga não dá para ler os CPFs gravados.

   Google Agenda (opcional; sem ele o sistema usa só os horários do banco). Veja [Configurar o Google Agenda](#configurar-o-google-agenda).

4. Aplique as migrations:

   ```bash
   dotnet ef database update --project src/ClinicAgent.Infrastructure --startup-project src/ClinicAgent.API
   ```

5. Execute a aplicação:

   ```bash
   dotnet run --project src/ClinicAgent.API
   ```

   Em desenvolvimento, o Swagger fica disponível e `GET /health/database` confirma a conexão com o banco.

   Para testar o cadastro com OTP: `POST /api/patients/register` envia o código para o e-mail,
   `POST /api/patients/verify-email` confirma e `POST /api/patients/resend-email-code` reenvia (1 por minuto, até 5 vezes).
   O código vale 5 minutos e aceita até 5 tentativas erradas.

6. Rode os testes:

   ```bash
   dotnet test
   ```

## Configurar o envio de e-mail (código de verificação)

O remetente já está em `appsettings.Development.json` (`Email:GmailAddress`). Falta só a senha de app, que nunca vai para o repositório:

1. Na conta Google do remetente, ative a verificação em 2 etapas.
2. Crie uma senha de app em https://myaccount.google.com/apppasswords (16 letras).
3. No Visual Studio, clique com o botão direito em `ClinicAgent.API` > **Manage User Secrets** e cole:

   ```json
   {
     "Email": {
       "GmailAppPassword": "xxxx xxxx xxxx xxxx"
     }
   }
   ```

   (ou `dotnet user-secrets set "Email:GmailAppPassword" "xxxx xxxx xxxx xxxx"` dentro de `src/ClinicAgent.API`).
4. Reinicie a API e teste no Swagger: `POST /api/dev/test-email` com `{ "email": "seu-email@gmail.com" }`.
   A resposta mostra o provedor em uso (`Gmail` ou `Log`) e o e-mail deve chegar em segundos (confira o spam).
   Se a senha estiver errada, a API responde 503 dizendo que o Gmail recusou o login.

No Docker (`docker compose up -d --build`), a senha vai no arquivo `.env` em vez do User Secrets:
copie `.env.example` para `.env`, preencha `GMAIL_APP_PASSWORD=` e suba de novo. A API do container fica em
http://localhost:8080/swagger.

Essa rota só existe em desenvolvimento. Sem a senha de app, o código do cadastro aparece no log.

## Configurar o Google Agenda

O sistema lê os horários ocupados da agenda do profissional e cria um evento para cada consulta confirmada
(com convite para o e-mail do paciente). Cada clínica conecta a **própria** conta Google pelo fluxo
"Conectar Google Agenda"; o acesso fica guardado criptografado no banco, um por profissional.

### 1. Criar o app no Google Cloud (uma vez só, serve para todas as clínicas)

1. No [Google Cloud Console](https://console.cloud.google.com/), crie um projeto e ative a **Google Calendar API**.
2. Em **Google Auth Platform > Branding / Público-alvo** (tela de consentimento), escolha "Externo",
   preencha nome do app e e-mail de suporte. Enquanto estiver testando, adicione em **Usuários de teste**
   as contas Google que vão conectar (no modo de teste o acesso expira em 7 dias).
3. Em **Acesso a dados (Escopos)**, adicione `.../auth/calendar.events`, `openid` e `email`.
4. Em **Clientes > Criar cliente**, tipo "Aplicativo da Web", com estes URIs de redirecionamento autorizados:
   - `http://localhost:5064/api/google-calendar/callback` (Visual Studio)
   - `http://localhost:8080/api/google-calendar/callback` (Docker)
   - em produção, o endereço público, ex.: `https://api.suaclinica.com.br/api/google-calendar/callback`
5. Guarde o Client ID e o Client Secret (nunca no repositório):

   ```bash
   cd src/ClinicAgent.API
   dotnet user-secrets set "GoogleCalendar:ClientId" "..."
   dotnet user-secrets set "GoogleCalendar:ClientSecret" "..."
   ```

   No Docker, coloque `GOOGLE_CLIENT_ID` e `GOOGLE_CLIENT_SECRET` no arquivo `.env`.

Para vender para clínicas, publique o app (**Público-alvo > Publicar app**). Como a agenda é um escopo
sensível, o Google pede a verificação do app (política de privacidade e domínio próprio); sem ela a clínica
vê um aviso de "app não verificado" e o app fica limitado a 100 contas.

### 2. Conectar a agenda de uma clínica

1. `GET /api/professionals/{id}/google-calendar/connect` devolve `authorizationUrl`.
2. A clínica abre esse link, entra com a conta Google dela e autoriza. O link vale 15 minutos.
3. O Google volta para `/api/google-calendar/callback`, que mostra "Agenda conectada!".
   A agenda principal da conta (`primary`) passa a ser usada.
4. `GET /api/professionals/{id}/google-calendar` mostra a conta conectada.
   `PUT` no mesmo endereço escolhe outra agenda da conta; `DELETE` desconecta e revoga o acesso.
5. Teste: crie um evento qualquer na agenda e consulte `GET /api/professionals/{id}/availability`;
   o horário dele não deve aparecer como livre. Ao confirmar uma consulta, o evento aparece na agenda.

Se a clínica remover o acesso direto na conta Google, ver horários desse profissional passa a dar 503
até ela conectar de novo.

Modo antigo (uma clínica só): `GoogleCalendar:RefreshToken` com o token de uma conta fixa, usada por
quem ainda não conectou.

Alternativa: uma conta de serviço (`GoogleCalendar:ServiceAccountKeyPath` com o caminho do JSON da chave),
com a agenda compartilhada com o e-mail da conta de serviço ("Fazer alterações nos eventos").
É mais simples, mas o Google não deixa conta de serviço convidar pessoas, então o paciente não recebe convite.

Se o Google ficar fora do ar, marcar e ver horários falha com 503 (para não arriscar marcação dupla),
mas confirmar e cancelar continuam funcionando e o evento é ajustado depois.

## Roadmap

- [x] Modelagem das entidades e relacionamentos
- [x] Arquitetura em camadas
- [x] Banco de dados com EF Core e SQL Server (migrations)
- [x] Fluxo de autorização de contatos vinculados ao paciente
- [x] Endpoints da API para clínica, serviços, profissionais, agenda e agendamentos
- [x] Regras de agendamento (reserva, confirmação, remarcação, cancelamento, antecedências e limites)
- [x] Cadastro do paciente com confirmação de e-mail (OTP) e dependentes menores
- [x] Integração com o Google Agenda (OAuth por profissional)
- [x] Rotinas automáticas (expiração de reservas, lembretes, sincronização)
- [x] Docker Compose
- [x] Ferramentas de agendamento para o assistente de IA (tool calling)
- [ ] Agente conversacional com IA local (Ollama, via Microsoft.Extensions.AI)
- [ ] Interface de chat para demonstração
- [ ] Integração com o WhatsApp (Meta)

## Autor

**Lucas Domingos**

- LinkedIn: [lucasdomingosdev](https://www.linkedin.com/in/lucasdomingosdev/)
- GitHub: [lucas1vs](https://github.com/lucas1vs)

Feedbacks e sugestões são bem-vindos.
