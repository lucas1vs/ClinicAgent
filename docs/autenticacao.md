# Autenticação, papéis e isolamento entre clínicas

Quem entra na API é a **equipe da clínica**. O paciente não tem login: ele conversa pelo assistente.

## Primeiro administrador

Não existe conta padrão. O primeiro administrador é criado quando a API sobe, a partir da seção `Bootstrap` da configuração, **só se a clínica ainda não tiver nenhum administrador ativo**. A senha nunca vai para o repositório nem para o log.

```bash
cd src/ClinicAgent.API
dotnet user-secrets set "Bootstrap:AdminEmail" "voce@clinica.com"
dotnet user-secrets set "Bootstrap:AdminName" "Seu Nome"
dotnet user-secrets set "Bootstrap:AdminPassword" "<senha inicial>"
```

E diga qual é a clínica, de um destes jeitos:

| Situação | Configuração |
|---|---|
| Clínica já cadastrada | `Bootstrap:ClinicId`, ou `Bootstrap:ClinicPhoneNumber` com o telefone já cadastrado |
| Clínica nova | `Bootstrap:ClinicName`, `Bootstrap:ClinicPhoneNumber` e `Bootstrap:ClinicAddress` |

Suba a API. O log mostra o **id da clínica**, que é usado no login. Depois:

1. Entre e troque a senha (`POST /api/auth/change-password`).
2. Apague a configuração: `dotnet user-secrets remove "Bootstrap:AdminPassword"` (e as outras chaves `Bootstrap`).

No Docker, use as variáveis `BOOTSTRAP_*` do `.env` (veja `.env.example`). Em produção, use variáveis de ambiente (`Bootstrap__AdminEmail` etc.) e remova-as depois do primeiro uso.

Se o e-mail já tiver conta, ela é associada à clínica como administradora e a senha não muda. Configuração incompleta ou senha fraca impede a API de subir, com o motivo no erro.

## Chave do JWT

| Configuração | Padrão | |
|---|---|---|
| `Jwt:SigningKey` | nenhum | Segredo com pelo menos 32 bytes |
| `Jwt:AccessTokenMinutes` | 15 | De 1 a 60 |
| `Jwt:RefreshTokenDays` | 7 | Duração máxima da sessão, de 1 a 90 |
| `Jwt:Issuer` / `Jwt:Audience` | `ClinicAgent` / `ClinicAgent.API` | |

```bash
dotnet user-secrets set "Jwt:SigningKey" "$(openssl rand -base64 48)"
```

Em produção: variável `Jwt__SigningKey`. **Fora de Development a API não sobe sem uma chave válida.** Em Development, sem chave, ela gera uma temporária: funciona sem configurar nada, mas os tokens de acesso deixam de valer quando a API reinicia (a renovação continua funcionando). Trocar a chave invalida todos os tokens de acesso na hora.

## Entrar, renovar e sair

```bash
curl -X POST http://localhost:8080/api/auth/login -H "Content-Type: application/json" -d "{\"email\":\"voce@clinica.com\",\"password\":\"<senha>\",\"clinicId\":\"<id da clínica>\"}"
```

A resposta traz `accessToken`, `accessTokenExpiresAt`, `refreshToken`, `sessionExpiresAt`, `userId`, `clinicId` e `role`. Mande o token de acesso em todas as outras chamadas, no cabeçalho `Authorization: Bearer <accessToken>`. No Swagger, use o botão **Authorize**.

| Rota | O que faz |
|---|---|
| `POST /api/auth/login` | Entra em **uma** clínica. Para trabalhar em outra, faça login de novo com o id dela |
| `POST /api/auth/refresh` | `{ "refreshToken": "..." }` devolve um novo par. O token enviado deixa de valer |
| `POST /api/auth/logout` | Encerra a sessão atual |
| `POST /api/auth/logout-all` | Encerra todas as sessões do usuário, em todos os aparelhos e clínicas |
| `POST /api/auth/change-password` | Troca a própria senha e encerra as outras sessões |

- **Falha de login** é sempre a mesma resposta 401, sem dizer se foi o e-mail, a senha ou a clínica. Cinco senhas erradas bloqueiam a conta por 15 minutos.
- **Senha:** mínimo de 10 caracteres, com maiúscula, minúscula e número. Guardada só como hash, pelo ASP.NET Core Identity.
- **Refresh token:** 256 bits aleatórios, guardado só como SHA-256, vale uma vez. Se um token já usado aparecer de novo (inclusive em duas renovações simultâneas), a **sessão inteira é revogada**, porque alguém tem uma cópia. O cliente deve fazer uma renovação por vez.
- **A renovação não estende a sessão:** depois de `Jwt:RefreshTokenDays` é preciso entrar de novo.
- **Efeito imediato:** a cada requisição a API confere no banco se a sessão, o usuário, a associação, a clínica e o papel continuam valendo. Logout, desativação e troca de papel não esperam o token vencer.

## Usuários da clínica

Só `ClinicAdmin`, e só na clínica do próprio login.

| Rota | Corpo |
|---|---|
| `GET /api/clinics/{clinicId}/users` | |
| `POST /api/clinics/{clinicId}/users` (usuário novo) | `{ "email", "fullName", "password", "role" }` |
| `POST /api/clinics/{clinicId}/users/associations` (usuário que já existe, ou reativar) | `{ "email", "role" }` |
| `PUT /api/clinics/{clinicId}/users/{userId}/role` | `{ "role" }` |
| `DELETE /api/clinics/{clinicId}/users/{userId}` (desativa a associação) | |

- `role` é `"ClinicAdmin"` ou `"Receptionist"`. Uma pessoa pode ter papéis diferentes em clínicas diferentes.
- Desativar tira o acesso só àquela clínica. O usuário e os outros vínculos continuam.
- **O último administrador ativo** não pode ser desativado nem rebaixado (409), nem por duas requisições ao mesmo tempo (uma delas recebe 409).
- **Senha inicial:** quem cria o usuário conhece a senha dele. Por isso, até a pessoa trocar a senha, ela não pode ser associada a outra clínica nem cadastrar uma (409). Sem isso, o administrador de uma clínica entraria em outra com a conta do funcionário.

## Papéis e permissões

| Recurso | Recepcionista | Administrador |
|---|:-:|:-:|
| Ver dados da clínica, serviços, profissionais e horários livres | ✓ | ✓ |
| Ver e gerenciar consultas | ✓ | ✓ |
| Ver e cadastrar pacientes e dependentes, e registrar o aceite de privacidade | ✓ | ✓ |
| Ver conversas encaminhadas e devolvê-las à IA (rotas `/api/dev`) | ✓ | ✓ |
| Alterar dados da clínica, serviços e profissionais | | ✓ |
| Expediente e bloqueios de agenda | | ✓ |
| Ver, conectar e desconectar o Google Agenda | | ✓ |
| Gerenciar usuários e papéis | | ✓ |
| Cadastrar outra clínica (quem cadastra vira administrador dela) | | ✓ |
| Apagar o histórico de uma conversa (rota `/api/dev`) | | ✓ |

### Rotas anônimas

Toda rota exige login, a menos que tenha `[AllowAnonymous]`. Um teste compara a lista abaixo com as rotas reais e falha se aparecer outra.

| Rota | Por quê |
|---|---|
| `POST /api/auth/login` e `POST /api/auth/refresh` | É por onde se entra |
| `GET /api/google-calendar/callback` | O navegador volta do Google sem token. Só aceita o `state` assinado, com 15 minutos de validade, gerado para um administrador da clínica do profissional |
| `POST /api/dev/chat` | Só em Development. Simula o paciente; clínica e contato vêm da configuração do servidor |
| `POST /api/dev/test-email` | Só em Development. Diagnóstico do envio de e-mail |
| `GET /health/database` e Swagger | Só em Development |

## Como o isolamento funciona

1. **A clínica ativa vem só do token.** `HttpClinicContext` é o único lugar que a lê. Um `clinicId` no corpo é ignorado, e um `{clinicId}` diferente na URL responde 404 (`ClinicRouteFilter`).
2. **O banco filtra tudo por clínica.** `AppDbContext` tem um filtro global em todas as entidades ligadas a uma clínica. Um id de outra clínica, na URL ou no corpo, se comporta como um id que não existe: 404, com a mesma mensagem.
3. **Sem login, nada é visível.** Uma rota anônima não enxerga nenhuma clínica, a não ser as duas marcadas com `[SystemDataScope]` (callback do Google e chat de demonstração), que descobrem a clínica por outro meio confiável.
4. **O acesso do sistema é sempre pedido, nunca o padrão.** Rotinas automáticas e inicialização usam um escopo criado com `CreateSystemScope()`, que não tem efeito dentro de uma requisição. Fora de uma requisição e sem esse pedido, a consulta lança erro.
5. **Uma falha de injeção não abre os dados.** `AppDbContext` exige o `IClinicScope`, e a API confere os registros ao subir, em qualquer ambiente: se ele faltar, ela não sobe.
6. **Um teste confere o modelo:** uma entidade nova sem filtro precisa ser justificada na lista de exceções.

**Pacientes são de uma clínica.** A mesma pessoa em duas clínicas tem dois cadastros independentes, e o CPF é único *por clínica*. Assim nenhuma clínica descobre que um CPF existe em outra. O contato (telefone) é compartilhado, porque não guarda nada além do número e nenhuma rota o consulta.

### Onde está no código

| Camada | O quê |
|---|---|
| Domain | `ClinicMembership`, `UserSession`, `RefreshToken`, `ClinicRole` |
| Application | `UseCases/Auth`, `UseCases/ClinicUsers`, `Abstractions/Security` (`ICurrentUser`, `IClinicScope`) |
| Infrastructure | `Identity/` (Identity e JWT), filtro global em `AppDbContext`, `SystemDataAccess` (acesso do sistema) |
| API | `Security/` (políticas, contexto autenticado, filtro de rota), `AuthController`, `ClinicUsersController` |

## Atualizar um banco que já existe

A migration `AddIdentityAndClinicIsolation` só acrescenta tabelas e a coluna `Patients.ClinicId`; nenhum dado é apagado. Os pacientes atuais são ligados a uma clínica nesta ordem:

1. a clínica da consulta mais recente;
2. a clínica dos outros pacientes do mesmo telefone, se for uma só (dependentes);
3. a única clínica do banco, se houver só uma.

**Paciente com consultas em mais de uma clínica:** a migration `SplitPatientsSharedByClinics` cria um cadastro dele em cada uma das outras clínicas, com os mesmos dados e telefones autorizados, e liga as consultas de cada clínica ao cadastro dela. O original fica na clínica da consulta mais recente. Se a clínica já o tiver cadastrado de novo com o mesmo CPF, esse cadastro é usado. A partir daí os cadastros são independentes: mudar um não muda o outro.

**O aceite de privacidade não é copiado.** O aviso cita a clínica pelo nome ([regras de negócio, seção 12](regras-de-negocio.md)), então vale só para ela: o cadastro novo nasce com `PrivacyAcceptedAt` vazio. A confirmação do e-mail é copiada, porque prova apenas que o endereço é da pessoa. No cadastro original o aceite é mantido, mas o banco antigo não registrava em qual clínica ele foi dado. Para achar os pendentes: `SELECT PatientId, ClinicId FROM Patients WHERE PrivacyAcceptedAt IS NULL`. Depois que o paciente aceitar o aviso, a equipe registra com `POST /api/patients/{patientId}/privacy-acceptance` e o corpo `{ "accepted": true }`. Sem o aceite, o paciente não marca novas consultas (409); as que já existem podem ser confirmadas, remarcadas e canceladas.

Num banco com várias clínicas pode sobrar um caso:

- **Paciente sem nenhum vínculo** fica sem clínica e não aparece para ninguém. Basta cadastrá-lo de novo na clínica certa, ou preencher `Patients.ClinicId` à mão. Para achá-los: `SELECT PatientId, FirstName FROM Patients WHERE ClinicId IS NULL`.

## Limitações conhecidas

- **Sem recuperação de senha por e-mail.** O Identity já guarda o necessário (`SecurityStamp`, `AspNetUserTokens`) para uma etapa futura. Até lá não há como redefinir pela API a senha de quem a esqueceu.
- **Sem limite de tentativas por IP.** O bloqueio é por conta. Alguém pode tentar uma senha em muitas contas, ou bloquear uma conta por 15 minutos de propósito. Antes de abrir para a internet, ponha um limite no proxy.
- **Sem segundo fator (2FA)** e sem registro de auditoria de quem alterou o quê.
- **Um administrador descobre se um e-mail já tem conta** ao tentar criar ou associar um usuário, mas não em qual clínica.
- **Desativar a conta inteira** (`AspNetUsers.IsActive`) só pelo banco, porque um administrador de clínica não deve poder afetar o acesso da pessoa em outra.
