# ClinicAgent

Automação do agendamento e do gerenciamento de consultas em clínicas e consultórios, pelo WhatsApp, usando inteligência artificial.

> 🚧 **Projeto em desenvolvimento.** O backend de agendamento está pronto e testado: regras da agenda, cadastro de pacientes com confirmação de e-mail e integração com o Google Agenda. O agente conversacional usa um modelo de IA local, pelo Ollama, e já funciona por uma rota de demonstração, só em ambiente de desenvolvimento. A interface de chat e o WhatsApp ainda não existem; o WhatsApp entra quando houver uma clínica contratante.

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
| Regras de agendamento: reserva de 30 min, confirmação, remarcação, cancelamento, antecedência mínima de 5 h, máxima de 30 dias, prazo de 4 h para alterar, 2 remarcações por dia | Agente conversacional com IA local (Ollama, o provedor principal desta versão): funciona pela rota de demonstração `POST /api/dev/chat`, só em Development | Interface de chat para demonstração |
| Bloqueios de agenda pela clínica, com cancelamento das consultas do período | | Notificação à clínica quando a conversa é encaminhada |
| Cadastro de paciente com confirmação de e-mail (OTP), dependentes menores, autorização de contatos | | Envio real de lembretes e avisos ao paciente (hoje vão para o log) |
| CPF protegido (HMAC para busca, AES-GCM para guardar) | | Integração com o WhatsApp (Meta), quando houver clínica contratante |
| Google Agenda por profissional (OAuth): horários ocupados, evento ao confirmar, ajuste ao remarcar e cancelar | | |
| Rotinas automáticas: expiração de reservas, lembretes e sincronização com o Google | | |
| Histórico de conversas no SQL Server, com operações idempotentes e passagem para atendimento humano | | |
| Login da equipe (JWT com renovação e revogação), papéis de administrador e recepcionista e isolamento dos dados por clínica | | |
| Aviso de privacidade por clínica, versionado, com o aceite dado pelo próprio paciente (ou pelo responsável legal) na conversa e consulta de pendências pela equipe | | |
| Docker Compose (API + SQL Server + Ollama) e 662 testes automatizados (19 conversam com o modelo real e 26 usam um SQL Server real; todos rodam no CI) | | |

## Destaques técnicos

- **Regras no domínio e nos casos de uso.** Antecedências, prazos e limites ficam em `Domain/Policies/SchedulingPolicy.cs`; as transições de estado da consulta e da autorização de contatos ficam dentro das entidades. As regras estão descritas em [`docs/regras-de-negocio.md`](docs/regras-de-negocio.md).
- **Reserva temporária.** A consulta nasce `Pending` e segura o horário por 30 minutos. Sem confirmação, uma rotina automática a marca como `Expired` e o horário volta a ficar livre. Um índice único no banco impede duas consultas ativas no mesmo horário do mesmo profissional.
- **Disponibilidade real.** Horário livre = expediente do profissional, menos bloqueios, menos consultas ativas, menos eventos do Google Agenda. Se o Google ficar fora do ar, marcar falha com 503 em vez de arriscar marcação dupla.
- **Dados sensíveis.** CPF guardado com AES-GCM e buscado por HMAC; código de verificação do e-mail com validade, limite de tentativas e de reenvios; acesso de cada profissional ao Google Agenda guardado criptografado.
- **Isolamento entre clínicas.** A clínica ativa vem só do token, e um filtro global no EF Core aplica essa clínica a todas as consultas. Um id de outra clínica, na URL ou no corpo, responde 404 como se não existisse. Toda rota exige login por padrão, e logout, desativação e troca de papel valem na hora. Detalhes em [`docs/autenticacao.md`](docs/autenticacao.md).
- **Ferramentas para a IA (tool calling).** `Application/Assistant/SchedulingTools` expõe as ações de agendamento como métodos com descrição para o LLM. Cada ferramenta só chama um caso de uso existente; a identidade de quem conversa (`AssistantSession`, com clínica e contato) vem do servidor, nunca do LLM, e os ids que o LLM envia são conferidos contra a clínica da sessão.
- **IA local com modelo escolhido por teste.** O Ollama roda junto com o sistema: nenhuma mensagem de paciente sai para um provedor externo, e não há chave de API. O modelo foi escolhido comparando candidatos nas mesmas conversas em português, conferindo o que ficou gravado no banco. Trocar de modelo é mudar uma configuração. Detalhes em [`docs/ia-ollama.md`](docs/ia-ollama.md).
- **O modelo não é confiável por definição.** Ele só vê referências curtas no lugar dos ids do banco, os argumentos são validados antes de qualquer execução, e uma frase como "sua consulta foi marcada" só chega ao paciente se a operação estiver gravada.
- **Agente com histórico persistente.** `HandleChatMessageUseCase` monta o contexto (prompt + últimas mensagens do SQL Server), oferece as ferramentas via `ChatOptions.Tools` e deixa o loop de tool calling com o `FunctionInvokingChatClient`. Cada mensagem é um turno com controle de concorrência; o mesmo `messageId` não é processado duas vezes.
- **Operações idempotentes.** Marcar, confirmar, remarcar e cancelar ganham um registro `Started` antes de executar, com chave de idempotência única. Se o resultado ficar desconhecido (queda no meio), o código verifica o estado real no banco em vez de repetir; o evento do Google Agenda tem id derivado da consulta. Detalhes em [`docs/assistente.md`](docs/assistente.md).
- **Segurança no código, não só no prompt.** CPF, e-mail e telefone são removidos antes de gravar e antes do modelo; pedidos de atendente, urgências, reclamações e exclusão de dados vão para a clínica sem passar pelo modelo; com a conversa na clínica, nenhuma ferramenta roda.
- **Aceite de privacidade com evidência.** Cada clínica publica versões imutáveis do próprio aviso, com hash. O aceite só nasce de uma mensagem explícita do paciente depois de o texto oficial ter sido mostrado: a IA conduz a conversa, o código decide se a frase vale e grava quem respondeu, por quem, qual versão, quando e em que mensagem. Nenhuma rota da equipe registra aceite. Detalhes em [`docs/regras-de-negocio.md`](docs/regras-de-negocio.md#12-privacidade-lgpd).
- **Testes.** Domínio, casos de uso, infraestrutura (persistência com SQLite em memória) e integração da API com `WebApplicationFactory`. Concorrência, migrations e o registro do aceite de privacidade são testados em SQL Server real.
- **CI.** O GitHub Actions compila e roda todos esses testes a cada PR, com SQL Server. Um job separado sobe o Ollama e roda conversas com o modelo real.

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
- Ollama (IA local), Microsoft.Extensions.AI e OllamaSharp
- Entity Framework Core com SQL Server (migrations)
- ASP.NET Core Identity e JWT Bearer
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
│   ├── ClinicAgent.Infrastructure/  Persistência (EF Core), IA (Ollama), Google Agenda, e-mail, segurança e rotinas
│   └── ClinicAgent.API/             Endpoints, configuração e injeção de dependência
├── tests/
│   └── ClinicAgent.Tests/           Testes automatizados (xUnit)
├── docs/                        regras-de-negocio.md, assistente.md, ia-ollama.md e autenticacao.md
├── docker-compose.yml
└── ClinicAgent.sln
```

| Projeto | Responsabilidade |
|---------|------------------|
| `ClinicAgent.Domain` | `Entities/`, `Enums/`, `ValueObjects/` (CPF) e `Policies/` (regras da agenda). As regras de transição de estado ficam dentro das entidades. |
| `ClinicAgent.Application` | `UseCases/<Funcionalidade>`, `Validators/`, `Services/Scheduling` (disponibilidade), `Abstractions/Persistence` (repositórios), `Abstractions/Services` (agenda, e-mail, CPF, notificações), `Abstractions/Security` (usuário e clínica ativos) e `Assistant/` (agente, ferramentas, idempotência e dados pessoais). |
| `ClinicAgent.Infrastructure` | `Persistence/` (contexto, configurações, migrations e repositórios), `Services/Ai` (Ollama), `Services/Calendar`, `Services/Email`, `Services/Security`, `Services/Notifications`, `Identity/` (usuários, senhas e tokens) e `BackgroundJobs/`. |
| `ClinicAgent.API` | `Controllers/`, `DTOs/<Funcionalidade>`, `Security/` (políticas, contexto autenticado e filtro por clínica), tratamento de erros e `Program.cs`. |
| `ClinicAgent.Tests` | `Unit/Domain`, `Unit/Application`, `Unit/Infrastructure` (SQLite em memória), `Integration/Api`, `Integration/SqlServer` e `Integration/Ollama` (modelo real). |

### Entidades principais

`Clinic`, `Service`, `Professional`, `WorkingHours`, `ScheduleBlock`, `Patient`, `Contact`, `PatientContactAuthorization`, `PatientGuardianship`, `PrivacyNotice`, `PrivacyConsentRequest`, `PrivacyAcceptance`, `PrivacyRefusal`, `EmailVerification`, `Appointment`, `GoogleCalendarConnection`, `Conversation`, `ConversationMessage`, `ToolExecution`, `ClinicMembership`, `UserSession` e `RefreshToken`.

### Limitações conhecidas

- **Login sem recuperação de senha por e-mail, sem 2FA e sem limite de tentativas por IP** (o bloqueio é por conta). Veja [`docs/autenticacao.md`](docs/autenticacao.md#limitações-conhecidas).
- **O paciente não tem login.** As rotas de consulta são usadas pela equipe, que informa em nome de qual contato está agindo.
- **O aceite de privacidade só pode ser dado pelo chat de demonstração**, porque ainda não há WhatsApp. Até lá, pacientes reais ficam pendentes, o que não impede marcar. Dois adultos cadastrados com o mesmo telefone também ficam pendentes, porque não dá para saber quem respondeu: o paciente é avisado, e a equipe assume se ele responder. Veja [`docs/assistente.md`](docs/assistente.md#limitações-conhecidas).
- **Lembretes e avisos ao paciente ainda não são enviados:** a rotina gera o lembrete e o registra no log, até existir um canal (WhatsApp).
- **O agente só roda pela rota de demonstração** (`/api/dev/chat`, só em Development, sempre com o contato de demonstração da configuração). Não há rota de chat para o paciente até existir um canal que comprove quem ele é (WhatsApp).
- **A IA local é lenta sem placa de vídeo**, e um modelo pequeno às vezes não conclui o pedido na primeira tentativa. Veja os tempos e os erros observados em [`docs/ia-ollama.md`](docs/ia-ollama.md#limitações-conhecidas).
- **Encaminhamento para a clínica sem aviso:** a conversa muda de estado, mas ninguém é notificado; a equipe vê pela rota `/api/dev/conversations/human`.
- Outras limitações do agente (filtro de dados pessoais por padrões, orientação de saúde não auditada no texto do modelo, evento órfão no Google) estão em [`docs/assistente.md`](docs/assistente.md#limitações-conhecidas).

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

Swagger em http://localhost:8080/swagger. Na primeira vez o modelo de IA também é baixado (cerca de 3,3 GB);
acompanhe com `docker compose logs -f ollama-model`. A API não espera por isso: até o modelo ficar pronto, só o chat
responde 503. Para subir sem a IA: `AI_ENABLED=false` no `.env` e `docker compose up -d --build sqlserver api`.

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

   Login: a chave que assina os tokens e o primeiro administrador (sem conta padrão; veja [`docs/autenticacao.md`](docs/autenticacao.md)):

   ```bash
   cd src/ClinicAgent.API
   # Em Development é opcional: sem ela a API usa uma chave temporária. Fora de Development é obrigatória.
   dotnet user-secrets set "Jwt:SigningKey" "$(openssl rand -base64 48)"
   dotnet user-secrets set "Bootstrap:AdminEmail" "voce@clinica.com"
   dotnet user-secrets set "Bootstrap:AdminPassword" "<senha inicial>"
   dotnet user-secrets set "Bootstrap:ClinicName" "Nome da Clínica"
   dotnet user-secrets set "Bootstrap:ClinicPhoneNumber" "+5561999999999"
   dotnet user-secrets set "Bootstrap:ClinicAddress" "Endereço"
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

   As outras rotas exigem login: veja [Entrar na API](#entrar-na-api).

   Para testar o cadastro com OTP: `POST /api/patients/register` envia o código para o e-mail,
   `POST /api/patients/verify-email` confirma e `POST /api/patients/resend-email-code` reenvia (1 por minuto, até 5 vezes).
   O código vale 5 minutos e aceita até 5 tentativas erradas.

6. Rode os testes:

   ```bash
   dotnet test
   ```

   Não precisam de Google nem Gmail. Os que conversam com o modelo real aparecem como pulados sem o Ollama: veja [como rodar](docs/ia-ollama.md#testes-com-o-modelo-real). Os testes da API fazem login de verdade, com a autorização ligada.
   Os de concorrência, de migration e do aceite de privacidade precisam de um SQL Server e aparecem como pulados sem ele. Para rodá-los com o
   SQL Server do `docker compose` (cada teste cria e apaga o próprio banco `ClinicAgentTests_...`), no cmd:

   ```bat
   set SQLSERVER_TEST_CONNECTION=Server=localhost,1434;User Id=sa;Password=<senha do banco>;TrustServerCertificate=True
   dotnet test --filter "FullyQualifiedName~Integration.SqlServer"
   ```

   Só os de segurança: `dotnet test --filter "FullyQualifiedName~Authentication|FullyQualifiedName~Authorization|FullyQualifiedName~ClinicIsolation|FullyQualifiedName~ClinicUsers"`.

## Entrar na API

1. **Crie o primeiro administrador** com a seção `Bootstrap` (user-secrets ou `.env` no Docker) e suba a API. O log mostra o id da clínica. Se a clínica já está cadastrada, basta informar o telefone dela em `Bootstrap:ClinicPhoneNumber`.
2. **Entre:** `POST /api/auth/login` com `email`, `password` e `clinicId`. No Swagger, cole o `accessToken` no botão **Authorize**.
3. **Troque a senha** em `POST /api/auth/change-password` e remova a seção `Bootstrap`.
4. **Renove** com `POST /api/auth/refresh` (o token de acesso dura 15 minutos) e **saia** com `POST /api/auth/logout`.
5. **Cadastre a equipe** em `POST /api/clinics/{clinicId}/users`, ou associe quem já tem usuário em `POST /api/clinics/{clinicId}/users/associations`.

Papéis: `ClinicAdmin` faz tudo na própria clínica; `Receptionist` vê a agenda e cuida de consultas e pacientes. Tabela completa, chaves JWT, atualização de um banco existente e funcionamento do isolamento em [`docs/autenticacao.md`](docs/autenticacao.md).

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

## Testar o assistente de IA (Ollama)

O Ollama é o provedor de IA principal desta versão e vem ligado. Não precisa de chave nem de conta. A OpenAI não está implementada: ela é uma opção para uma evolução comercial futura, e não existe troca automática de provedor. Modelo, requisitos, configurações e solução de problemas: [`docs/ia-ollama.md`](docs/ia-ollama.md).

1. Suba tudo com `docker compose up -d --build` e espere o modelo: http://localhost:8080/health/ai responde `Ready` quando ele estiver instalado.
2. [Entre na API](#entrar-na-api) como administrador e cadastre um serviço, um profissional com expediente e um paciente com telefone (`POST /api/patients/register`, confirmando o e-mail).
3. Aponte o assistente para a clínica e o telefone do paciente: preencha `ASSISTANT_CLINIC_ID` e `ASSISTANT_DEMO_PHONE` no `.env` e rode `docker compose up -d` de novo.

   Pelo Visual Studio, use user-secrets no projeto `ClinicAgent.API` e abra a porta do Ollama só para o seu computador:

   ```bash
   docker compose -f docker-compose.yml -f docker-compose.ollama-port.yml up -d sqlserver ollama ollama-model
   dotnet user-secrets set "Assistant:ClinicId" "<id da clínica>"
   dotnet user-secrets set "Assistant:DemoContactPhone" "<telefone do paciente>"
   ```

4. Converse (no cmd do Windows; pelo Visual Studio, troque 8080 pela porta do perfil):

   ```bash
   curl -X POST http://localhost:8080/api/dev/chat -H "Content-Type: application/json" -d "{\"message\":\"Quais serviços vocês têm?\",\"messageId\":\"m1\"}"
   ```

   A resposta traz `conversationId`, `status` (`Assistant` ou `Human`), `reply`, `handedOff` e `duplicate`.

Outras rotas de demonstração: `GET /api/dev/conversations/human` (conversas esperando a clínica), `POST /api/dev/conversations/{id}/return-to-assistant` (fica registrado quem está logado) e `DELETE /api/dev/conversations/{id}` (exclusão do histórico, só administrador). As três exigem login; só o chat é anônimo.

Configuração (`Assistant`): `MaxHistoryMessages` (20), `MaxPatientMessageLength` (1000), `ModelTimeoutSeconds` (240), `TurnLeaseSeconds` (300) e `HistoryRetentionDays` (180, para qualquer conversa, inclusive as que estão com a clínica; 0 desliga). Como o agente trata histórico, falhas e dados pessoais: [`docs/assistente.md`](docs/assistente.md).

## Aviso de privacidade

1. **Publique o aviso da clínica** (administrador): `POST /api/clinics/{clinicId}/privacy-notices` com `{ "content": "..." }`. Há um texto sugerido em [`docs/regras-de-negocio.md`](docs/regras-de-negocio.md#12-privacidade-lgpd). Sem aviso publicado, nada é apresentado. Publicar de novo cria a próxima versão, e quem aceitou a anterior volta a ficar pendente.
2. **O paciente responde na conversa.** Mande "Oi" no [chat de demonstração](#testar-o-assistente-de-ia-ollama): a resposta traz o texto oficial. Depois mande "Li e aceito" ou "Não aceito o aviso".
3. **A equipe consulta** (administrador ou recepcionista):
   - `GET /api/clinics/{clinicId}/privacy-pending`: pacientes sem aceite da versão vigente;
   - `GET /api/patients/{id}/privacy`: situação na versão vigente, última solicitação, responsável legal e histórico de aceites e recusas, com versão, data, quem respondeu e evidência;
   - `GET /api/clinics/{clinicId}/privacy-notices`: todas as versões.
4. **Dependente menor:** o responsável legal é informado no cadastro (`POST /api/patients/dependents`, com `guardianPatientId`, `guardianContactId` e `relationship`, que é `"Parent"` ou `"LegalGuardian"`). Para menores cadastrados antes disso, `PUT /api/patients/{id}/guardian`.

A equipe não registra aceite: não existe rota para isso, e o cadastro não tem mais o campo `privacyNoticeAccepted`.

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

1. Logado como administrador, `GET /api/professionals/{id}/google-calendar/connect` devolve `authorizationUrl`.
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
- [x] Agente conversacional com IA local (Ollama, via Microsoft.Extensions.AI), com histórico no SQL Server (rota de demonstração)
- [x] Ollama como provedor principal, com modelo avaliado em português e testes com o modelo real no CI
- [x] Login da equipe, papéis e isolamento entre clínicas
- [x] Aviso de privacidade por clínica, com aceite do paciente pela conversa
- [ ] Interface de chat para demonstração
- [ ] Integração com o WhatsApp (Meta)
- [ ] Avaliar um provedor de IA pago (por exemplo, OpenAI) para a versão comercial

## Autor

**Lucas Domingos**

- LinkedIn: [lucasdomingosdev](https://www.linkedin.com/in/lucasdomingosdev/)
- GitHub: [lucas1vs](https://github.com/lucas1vs)

Feedbacks e sugestões são bem-vindos.
