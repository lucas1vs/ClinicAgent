# Assistente de IA: como funciona

Este documento descreve o agente conversacional que já está no código: como uma mensagem é tratada, o que fica gravado, como as falhas são tratadas e o que ainda não é garantido. As regras de negócio estão em [`regras-de-negocio.md`](regras-de-negocio.md), e o provedor de IA (modelo, configuração, Docker e testes com o modelo real) em [`ia-ollama.md`](ia-ollama.md).

## Visão geral

```text
POST /api/dev/chat (só em Development)
  -> AssistantSessionResolver      clínica da configuração + contato de demonstração (nunca do corpo da requisição)
  -> HandleChatMessageUseCase      um "turno" por mensagem do paciente
       -> PersonalDataRedactor     tira CPF, e-mail e telefone antes de gravar e antes do modelo
       -> HandoffDetector          pedido de pessoa, urgência, reclamação, exclusão de dados: vai para a clínica sem o modelo
       -> IChatClient              Ollama via Microsoft.Extensions.AI, com UseFunctionInvocation (loop de ferramentas)
            -> OllamaCallClient    uma chamada ao Ollama; traduz as falhas (fora do ar, sem modelo, tempo esgotado)
            -> GuardedAIFunction -> ToolReferences -> ToolExecutionGuard -> SchedulingTools e PrivacyTools -> casos de uso
       -> SchedulingClaims         tira da resposta o que o modelo afirmou e o banco não confirma
       -> PrivacyReplyComposer     anexa o aviso oficial ou a confirmação do aceite à resposta
       -> grava a resposta e fecha o turno
```

A IA só escolhe a ferramenta e os parâmetros. Quem valida e grava são os casos de uso. `ClinicId` e `ContactId` vêm da `AssistantSession`, montada no servidor: nada que o modelo ou o paciente escreva muda a identidade da sessão, e o histórico nunca é usado para autorizar nada.

## Conversa e histórico

- **Uma conversa por clínica e contato** (índice único `ClinicId + ContactId`). É uma conversa **permanente**, como um chat do WhatsApp: não existem várias conversas independentes. O cliente nunca envia um id de conversa.
- **Mensagens** (`ConversationMessages`): id, conversa, posição (`Sequence`, única por conversa), papel (paciente ou assistente), conteúdo já sem dados pessoais, data e hora, id externo opcional (`ExternalMessageId`, único por conversa) e, nas respostas, a mensagem que elas respondem (`ReplyToMessageId`, única).
- **Contexto do modelo**: prompt de sistema + as últimas `Assistant:MaxHistoryMessages` mensagens (padrão 20) + a mensagem nova. Turnos que falharam ou ainda estão em andamento ficam fora do histórico.
- **Chamadas de ferramentas não são gravadas como mensagens.** O banco é a fonte da verdade das consultas: o modelo consulta de novo com `ListarMinhasConsultas` quando precisa. As operações que alteram dados ficam registradas em `ToolExecutions` (abaixo), com um resultado mínimo e sem dados do paciente.

## Turnos e concorrência

Cada mensagem do paciente é um turno com estado (`TurnStatus`): `Processing`, `Answered`, `Failed` ou `ForClinic`.

1. A mensagem é gravada **antes** de chamar o modelo, e a conversa guarda o turno em andamento (`ProcessingMessageId`, `ProcessingStartedAt`).
2. A conversa tem um token de concorrência (`Version`). Se duas requisições tentarem reservar a mesma conversa ao mesmo tempo, só uma passa; a outra recebe **409**.
3. Enquanto um turno está em andamento (prazo `Assistant:TurnLeaseSeconds`, padrão 300 s), outra mensagem na mesma conversa recebe **409**.
4. O modelo tem um tempo máximo (`Assistant:ModelTimeoutSeconds`, padrão 240 s), sempre menor que o prazo do turno. Passado o prazo, a requisição original com certeza terminou, e o que ficou pela metade pode ser verificado com segurança.

## Mensagens repetidas

- O mesmo `messageId` de uma mensagem já respondida devolve a mesma resposta (`duplicate: true`), sem chamar o modelo.
- O mesmo `messageId` com **outro conteúdo** é recusado com **409**. A comparação usa um HMAC do texto original (`ContentFingerprint`), então o texto original (que pode ter CPF) não é guardado.
- Um turno que falhou (`Failed`) pode ser tentado de novo com o mesmo `messageId`: ele é retomado, sem duplicar a mensagem (se ainda for a última da conversa).

## O modelo como componente não confiável

O texto e os argumentos do modelo passam por estas barreiras, todas no código:

| Risco | O que o código faz |
|---|---|
| Id inventado, trocado ou de outra pessoa | O modelo nunca vê ids do banco. `ToolReferences` entrega referências curtas que valem só para aquela mensagem e têm tipo (`servico-1`, `consulta-2`), e os casos de uso continuam conferindo clínica e contato. |
| Escolher um entre pacientes com o mesmo nome | Uma referência válida não prova que é a pessoa certa. `BookAppointmentUseCase` recusa a marcação antes de consultar a agenda e de gravar qualquer coisa (`PatientIdentity`, detalhes em "Pacientes com o mesmo nome"). |
| Argumento ausente, desconhecido ou com formato errado | `ToolArgumentValidator` recusa antes de registrar ou executar. A resposta de erro lista os valores que existem para aquele contato, para o modelo corrigir em vez de adivinhar. |
| Referência esquecida de uma mensagem para a outra | O prompt repete só as que a conversa já pede: o paciente único (com o nome só se ele já apareceu na conversa), os pacientes já citados (nome mínimo), as reservas sem resposta e, se o paciente falou em cancelar ou remarcar, as consultas ativas. |
| Confirmar, remarcar ou cancelar o que não existe | Só vão para o modelo as ferramentas que podem funcionar naquele momento: `ConfirmarConsulta` aparece quando há uma reserva esperando resposta; `RemarcarConsulta` e `CancelarConsulta`, quando há consulta ativa. Não é autorização: os casos de uso continuam conferindo tudo. |
| Dizer que fez sem chamar a ferramenta, ou desistir depois de um argumento recusado | O backend avisa o modelo e dá **uma** segunda chance, dentro do mesmo tempo limite. Nunca depois de uma operação concluída ou com resultado desconhecido. O aviso não é gravado na conversa. |
| Conta de data errada ("amanhã", "quarta-feira") | `DateMentions` transforma os dias que o paciente citou em datas e as coloca no prompt. |
| "Sua consulta foi marcada" sem ter sido | `SchedulingClaims` compara as frases que afirmam marcação, confirmação, remarcação ou cancelamento com as operações gravadas e com as consultas do banco. Frase falsa sai, e entra um texto fixo com a situação real. |
| Operação feita que o modelo esqueceu de contar, ou contou com data errada | O texto fixo da operação gravada é acrescentado. |
| Reservar e confirmar sozinho | `ToolExecutionGuard` recusa `ConfirmarConsulta` na mesma mensagem da reserva: o paciente vê o que foi reservado e responde antes. |
| Rascunhos entre uma ferramenta e outra | Só a última mensagem do modelo vai para o paciente. |

### Pacientes com o mesmo nome

Quando o mesmo contato pode marcar para dois pacientes com o mesmo primeiro nome, quem escolhe o cadastro não pode ser o modelo. `PatientIdentity` decide no servidor, dentro de `BookAppointmentUseCase`, antes de ler o Google Agenda, reservar o horário ou gravar a consulta:

| Situação | O que acontece |
|---|---|
| Nenhum outro paciente do contato tem o mesmo primeiro nome | Marca normalmente. |
| Nomes completos diferentes (João Silva e João Costa) | Marca só se o servidor identificou **um único** paciente no que o próprio contato escreveu ("João Costa", "João C." ou, numa resposta curta, "é o Costa"). O assistente pode perguntar antes; se o modelo tentar marcar sem isso, a tentativa é recusada, e o código passa a conversa para a clínica com um texto fixo, sem nomes. Se o modelo só escolheu o cadastro errado, ele recebe o erro e pode corrigir. |
| Nomes completos iguais, sem contar maiúsculas, acentos, espaços e "da/de/dos" | Sempre recusa. O código passa a conversa para a clínica com um texto fixo, mesmo que o modelo ignore o erro ou diga que marcou. |

- Nos testes, o modelo às vezes não encaminhava: consultava horários até estourar o tempo. Por isso, se o pedido já é claro ("quero marcar para o João") e o contato não tem consulta ativa, o código passa a conversa para a clínica **sem chamar o modelo**. O mesmo vale se o modelo estourar o tempo depois de o paciente citar um nome repetido. Isso só evita espera: a trava do caso de uso não depende desse atalho.
- **O que vale como identificação:** a mensagem mais nova que fala dos homônimos decide. Se ela cita dois deles, mesmo que um só pelo sobrenome, traz o primeiro nome sem sobrenome, tem uma negação no trecho do nome ("João Silva, não João Costa", "não é o João Costa") ou diz "o outro", ninguém está identificado, nem quem foi citado antes. Uma mensagem posterior e clara resolve. O servidor não tenta interpretar a frase: na dúvida, recusa. Por isso, às vezes ele recusa uma frase que uma pessoa entenderia.
- **Validade:** a citação vale por 2 horas. Mensagens que o modelo não conseguiu responder também contam, para uma correção não se perder.
- Só contam pacientes ativos, da mesma clínica e que o mesmo contato pode agendar.
- Quem lê o que o paciente escreveu é o servidor (`PatientNames.FindCited`). O modelo não tem como informar que a identificação foi feita.
- O caso de uso é restritivo por padrão: um caminho novo que não informe quem identificou o paciente fica bloqueado. Só a rota da equipe (`POST /api/appointments`, com login) marca para nomes iguais, porque ali uma pessoa escolhe o cadastro.
- Confirmar, remarcar e cancelar partem de uma consulta que já tem paciente, então não passam por essa regra.
- A tentativa recusada fica em `ToolExecutions` como `Failed`, sem nome.

## Operações que alteram dados (idempotência)

Marcar, confirmar, remarcar, cancelar e registrar a manifestação de privacidade passam pelo `ToolExecutionGuard`:

1. Calcula a **chave de idempotência**: SHA-256 de (turno + ferramenta + argumentos normalizados). A chave vai **em cada chamada** (`AIFunctionArguments.Context`, fora do esquema que o modelo vê), sem estado compartilhado entre chamadas.
2. Se já existe registro com essa chave, devolve o resultado gravado e **não executa de novo**.
3. Grava o registro com status **`Started` antes** de executar (índice único na chave).
4. Executa. Recusa da regra de negócio = `Failed` (falha confirmada, nada foi feito). Sucesso = `Succeeded`, com o resultado mínimo (id, status, início e fim da consulta).
5. **Erro inesperado = resultado desconhecido.** As alterações pendentes na memória são descartadas, e o estado real é verificado no banco (`ToolExecutionReconciler`). A operação nunca é repetida automaticamente.

**Chamadas em paralelo:** a configuração usa `AllowConcurrentInvocation = false`, e o guard também roda uma chamada de ferramenta por vez (as ferramentas usam o mesmo `DbContext`, que não é thread-safe). Assim, mesmo que alguém ligue a execução em paralelo no `FunctionInvokingChatClient`, duas operações da mesma resposta não se misturam.

Verificação do estado real:

| Operação | Feito (`Succeeded`) | Não feito (`NotExecuted`) |
|----------|---------------------|---------------------------|
| Marcar / Remarcar | existe consulta com a mesma chave (`Appointment.IdempotencyKey`, índice único) | não existe |
| Confirmar | consulta `Confirmed` | `Pending` ou `Expired` |
| Cancelar | consulta `Cancelled` | `Pending` ou `Confirmed` |
| Registrar manifestação de privacidade | existe aceite ou recusa com a mensagem do turno como evidência | não existe |

Qualquer outro caso fica **`Unknown`**: a conversa vai para a clínica com o motivo "Operação com resultado desconhecido", e o paciente recebe uma mensagem dizendo que nada será repetido automaticamente.

Se a aplicação cair no meio do turno, o registro fica em `Started`. Quando o prazo do turno passa, a próxima mensagem da conversa verifica esses registros antes de qualquer outra coisa.

**Modelo falhou depois de uma operação concluída:** não há erro 503. O código monta a resposta com textos fixos, usando **só o resultado gravado** em `ToolExecutions` (por exemplo: "Reservei o horário de 08/12/2026 às 09:00..."). Sem operação concluída, a resposta é 503, e o turno fica `Failed`.

### Google Agenda

O SQL Server é a fonte da verdade das consultas. O Google Agenda é sincronizado a partir dele (`CalendarSync`), e uma transação do banco não protege a chamada ao Google:

- O evento é criado com um **id derivado do id da consulta** (`CalendarEventIds.ForAppointment`). Se a aplicação cair depois de criar o evento e antes de gravar no banco, a nova tentativa recebe "já existe" (409) do Google: o serviço busca o evento existente (e o restaura, se estiver apagado) em vez de criar outro.
- Apagar um evento que já não existe (404/410) conta como sucesso.
- Uma consulta confirmada sem evento é recriada pela rotina automática que já existia.

## Atendimento humano

- **Pela IA:** a ferramenta `EncaminharParaClinica` passa a conversa para a clínica (`Human`). A partir daí, **o código recusa qualquer outra ferramenta** naquela resposta, e o paciente recebe um texto fixo de encaminhamento (o texto do modelo é descartado).
- **Pela regra no código** (`HandoffDetector`, sem chamar o modelo): pedido para falar com uma pessoa, possível urgência (com orientação de ligar 192 ou procurar um pronto-socorro), reclamação ou pedido de exclusão de dados.
- **Com a conversa em `Human`:** a mensagem do paciente é gravada para a equipe (`ForClinic`). O modelo e as ferramentas não rodam.
- **Registro:** motivo (`HandoffReason`), data e hora (`HandedOffAt`), quem devolveu (`ReturnedBy`) e quando (`ReturnedAt`).
- **Rotas de demonstração:** `GET /api/dev/conversations/human` lista as conversas esperando a clínica; `POST /api/dev/conversations/{id}/return-to-assistant` devolve a conversa para a IA e registra o usuário logado. As duas exigem login e só alcançam a clínica do token.

## Aviso de privacidade

As regras estão em [`regras-de-negocio.md`, seção 12](regras-de-negocio.md#12-privacidade-lgpd). A IA conduz a conversa; quem decide e grava é o código.

1. **Apresentar.** Quando falta o aceite da versão vigente, `PrivacyReplyComposer` anexa o texto oficial, lido do banco, à resposta do assistente. O modelo não escreve esse texto e é instruído a não resumi-lo. O texto e o pedido em aberto (`PrivacyConsentRequests`) são gravados juntos, então uma conversa interrompida continua de onde parou.
2. **Ler a resposta.** `PrivacyAnswerDetector` compara a mensagem com uma lista fechada de frases. Dúvida, pergunta ou frase desconhecida nunca viram aceite.
3. **Registrar.** `RegisterPrivacyManifestationUseCase` é o único caminho que cria um aceite ou uma recusa. Ele exige a mensagem do turno em andamento, um pedido apresentado antes dela e a versão ainda vigente e íntegra. Um índice único impede duplicar: um aceite por paciente e versão, uma recusa por paciente e mensagem.
4. **Confirmar.** O texto "Seu aceite foi registrado" vem do resultado gravado, nunca do modelo. Se nada foi gravado, frases do modelo afirmando o registro são retiradas da resposta.

**Quando não dá para saber quem está falando** (mais de um adulto dono do mesmo telefone, ou nenhum), o aviso não é apresentado e nenhum cadastro é alterado. O código explica isso uma vez por versão do aviso (`Conversations.IdentityUnclearNotifiedAt`), sem citar nomes. Depois da explicação, uma resposta explícita ao aviso passa a conversa para a clínica com um texto fixo, e um pedido para vê-lo faz o mesmo a qualquer momento. Uma frase que cita o aviso ("não aceito o aviso") vale em qualquer ponto; um "não aceito" sozinho só se a mensagem anterior do assistente tratou apenas disso, com no máximo um cumprimento. Se ela tinha qualquer outra frase do modelo, como a oferta de um horário, o código não tenta adivinhar: não encaminha, o assistente segue com a consulta e, se nada foi marcado, a resposta explica como dizer que era sobre o aviso. "Aceito esse horário" nunca conta. Só receber a explicação não encaminha, porque isso impediria o paciente de marcar pela conversa.

| Ferramenta | Parâmetros que o modelo escolhe |
|---|---|
| `ApresentarAvisoPrivacidade` | nenhum |
| `RegistrarManifestacaoPrivacidade` | `aceita` (sim ou não), conferido com a mensagem do paciente |

Clínica, contato, paciente, versão, data e evidência vêm do servidor. Se o modelo chamar a ferramenta sem uma resposta explícita, ela recusa. Se ele esquecer de chamar, ou falhar, o servidor registra a resposta explícita do mesmo jeito, uma vez só.

O canal vem da `AssistantSession`. Uma integração com o WhatsApp só precisa montar a sessão com `ConversationChannel.WhatsApp` e o telefone verificado; o fluxo é o mesmo.

## Dados pessoais (LGPD)

- O texto oficial do aviso não passa pelo filtro abaixo, para ser mostrado exatamente como foi publicado.
- O assistente **não pede** CPF, nome, e-mail nem outros dados pessoais nesta etapa (regra no prompt; o canal não faz cadastro).
- Mesmo assim, o paciente pode mandar dados por conta própria. **CPF, e-mail e telefone são trocados por marcadores** antes de gravar e antes de mandar ao modelo (`PersonalDataRedactor`). A resposta do modelo passa pelo mesmo filtro.
- **Nome do paciente:** o modelo nunca recebe o nome completo do cadastro. `SchedulingTools` reduz o nome antes de devolver qualquer resultado (`PatientNames`), então o resultado da ferramenta, o erro com os valores que existem e o prompt usam o mesmo nome mínimo:
  - normalmente, só o primeiro nome ("João");
  - com homônimos no mesmo contato, o mínimo que os diferencia: o nome composto ("João Pedro"), depois as iniciais ("João S."), depois até três letras de cada sobrenome ("João Sil."), sem escrever o sobrenome inteiro;
  - se o próprio paciente escreve o sobrenome ("João Costa"), o servidor reconhece qual homônimo é e diz isso ao modelo com as palavras que já estão na conversa;
  - com nomes iguais em tudo, só o primeiro nome. O prompt avisa que não dá para saber quem é quem, e o backend recusa a marcação.
- Quem identifica o paciente nas ferramentas é a referência (`paciente-1`), que também vem em cada consulta. O nome só ajuda o modelo a entender de quem a conversa fala.
- **O que chega ao modelo:** dados públicos da clínica (serviços, preços, profissionais com nome completo, endereço, telefone, Pix), as mensagens recentes já filtradas, os nomes mínimos e, das consultas ativas, serviço, profissional, data, hora e situação. Não vão CPF, e-mail, telefone, data de nascimento, sobrenome do cadastro nem ids do banco.
- **Retenção:** conversas sem mensagens há mais de `Assistant:HistoryRetentionDays` dias (padrão 180; 0 desliga) são apagadas pela rotina automática, com as mensagens e o registro de operações. Vale para **qualquer status, inclusive conversas com a clínica**: como a clínica não é notificada, uma conversa esquecida não pode guardar dados para sempre. Cada mensagem do paciente (também as que ficam para a clínica) conta como atividade. Uma conversa com turno em andamento (`ProcessingMessageId` preenchido) nunca é apagada, por mais antigo que seja o turno: ele é verificado e fechado na próxima mensagem da conversa.
- **Exclusão a pedido:** o pedido vai para a clínica (`HandoffDetector`), que apaga com `DELETE /api/dev/conversations/{id}`. As consultas, os aceites e as recusas do aviso de privacidade não são apagados, porque são registros da clínica. Eles guardam só a frase da resposta, não a conversa.
- **Exclusão atômica:** a exclusão (a pedido ou pela retenção) apaga operações, mensagens e conversa numa única transação. Se uma etapa falhar, nada é apagado.

## Segurança do endpoint

A equipe da clínica entra com login ([`autenticacao.md`](autenticacao.md)), mas o **paciente não tem login**. Por isso não existe rota pública de chat:

- Todas as rotas `/api/dev/...` do assistente respondem 404 fora de `Development`.
- As rotas de conversas (`/api/dev/conversations/...`) exigem login. Só o chat é anônimo, porque simula o paciente.
- O contato é sempre o telefone de demonstração da configuração (`Assistant:DemoContactPhone`). O corpo só tem `message` e `messageId`; qualquer campo extra (contato, clínica, conversa) é ignorado.
- Com a IA desligada (`Ai:Enabled=false`), a rota de chat responde 503.
- `GET /health/ai` também só existe em Development, e responde apenas a situação e o nome do modelo.

## Limitações conhecidas

- **Sem notificação à clínica** quando a conversa é encaminhada: a equipe só vê pela rota de demonstração.
- **O filtro de dados pessoais é por padrões** (CPF, e-mail, telefone). Nomes, endereços e relatos de saúde em texto livre continuam passando e ficam no histórico até a retenção ou a exclusão. Onze dígitos seguidos são tratados como CPF, mesmo quando são um celular.
- **O nome mínimo vale para o que sai do cadastro.** Se o próprio paciente escrever um sobrenome, ele vai na mensagem. O aviso de privacidade cita o primeiro nome como está no cadastro ("João Pedro") e fica no histórico que o modelo lê. Se a equipe cadastrar o sobrenome no campo do primeiro nome, ele pode aparecer quando houver homônimos.
- **Dois cadastros com nome igual em tudo** não têm como ser diferenciados pela conversa. A consulta nova só sai pela recepção.
- **Homônimos citados há mais de 2 horas** (ou fora do histórico recente) precisam ser citados de novo.
- **Troca de paciente sem citar nome:** se o contato disse "João Costa" e depois escreve só "agora é para mim", o servidor não percebe a troca. O paciente ainda vê o nome na reserva antes de confirmar.
- **Não dá para garantir por código que o modelo nunca escreva uma orientação de saúde** no texto. O prompt proíbe, e os casos óbvios vão para a clínica antes do modelo, mas a resposta do modelo não é auditada.
- **O detector de encaminhamento é uma lista simples de expressões**: pega os casos óbvios, não entende contexto.
- **Evento órfão no Google Agenda:** se a aplicação cair depois de criar o evento e a confirmação nunca for repetida (a reserva expira), o evento fica na agenda e precisa ser apagado à mão.
- **Conversa permanente:** o modelo só vê as últimas mensagens, e uma conversa antiga continua na mesma linha até a retenção apagá-la.
- **Aceite só pelo chat de demonstração.** Sem o WhatsApp, os aceites são gravados com o canal `DevelopmentChat`, e o telefone vem da configuração: servem para demonstração, não como prova.
- **Quem responde é identificado pelo telefone.** O sistema não tem como saber se outra pessoa usou o aparelho, e depende de a equipe ter cadastrado o telefone certo.
- **Dois adultos cadastrados com o mesmo telefone** ficam pendentes, porque não há como distinguir quem escreveu. O sistema explica e encaminha para a equipe, mas ainda não existe rota para corrigir a qual cadastro um telefone pertence.
- **Menor que completa 18 anos:** o aceite dado pelo responsável continua no histórico e valendo para aquela versão. A partir daí o responsável não responde mais por ele, e a próxima versão precisa ser aceita pelo próprio paciente.
- **Com a conversa em atendimento humano**, um "Li e aceito" fica gravado como mensagem, mas não vira aceite. O paciente responde de novo quando a conversa voltar para a IA.
- **A lista de frases de aceite é curta de propósito:** um aceite escrito de outro jeito recebe o lembrete em vez de ser registrado.
- **Retirar do texto do modelo uma falsa afirmação de aceite usa padrões**, então uma frase incomum pode passar. O registro no banco não é afetado.
- **`SchedulingClaims` e `DateMentions` reconhecem padrões.** Uma afirmação falsa escrita de um jeito incomum pode passar, e um dia citado de outro modo ("na outra semana") fica por conta do modelo. O que está gravado no banco não é afetado.
- **O modelo pode errar o pedido.** O código garante que nada inválido é gravado e que a resposta não mente sobre o que foi gravado, mas não que o modelo entendeu o paciente. Por isso a confirmação do paciente antes de marcar continua valendo. Os erros observados estão em [`ia-ollama.md`](ia-ollama.md#limitações-conhecidas).
