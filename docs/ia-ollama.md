# IA local com Ollama

O **Ollama é o provedor de IA principal da versão atual** do ClinicAgent. O modelo roda junto com o sistema, sem chave de API e sem mandar mensagens de pacientes para fora. A **OpenAI é uma possibilidade para uma evolução comercial futura**: não está implementada, e não existe troca automática de um provedor para outro. Se o Ollama ficar fora do ar, o assistente avisa que está indisponível; ele nunca procura outro serviço.

Como o agente trata conversa, ferramentas e dados pessoais está em [`assistente.md`](assistente.md). Aqui ficam o modelo, a configuração, o Docker, os testes e a solução de problemas.

## Arquitetura

```text
HandleChatMessageUseCase (Application)      só conhece IChatClient, do Microsoft.Extensions.AI
  -> FunctionInvokingChatClient             laço de ferramentas, uma por vez, até Ai:MaxToolIterations rodadas
  -> parâmetros da seção Ai                 temperatura, contexto, limite de saída, raciocínio
  -> OllamaCallClient                       traduz falhas e registra tempo e tokens, sem conteúdo
  -> OllamaApiClient (OllamaSharp)          HTTP para Ai:Endpoint
```

Só `ClinicAgent.Infrastructure` conhece o Ollama, em `Services/Ai` e no método `AddAi`. Para acrescentar outro provedor: um método em `ChatClientFactory`, a tradução das falhas dele para `AssistantModelException` e a escolha por `Ai:Provider`. O agente, as ferramentas e as regras não mudam.

A IA **interpreta** a mensagem e **sugere** a ferramenta. O backend valida, decide e grava. O modelo é tratado como não confiável: veja [as barreiras](assistente.md#o-modelo-como-componente-não-confiável).

## Modelo escolhido: `qwen3.5:4b`

A escolha foi feita comparando modelos pequenos nas mesmas 15 conversas em português ([testes com o modelo real](#testes-com-o-modelo-real)), na mesma máquina, sem placa de vídeo. Um teste só passa se o resultado certo estiver no banco. Os candidatos saíram da [lista do Ollama com licenças](https://cohorte.co/blog/ollama-models-list) e de [comparações públicas de uso de ferramentas](https://www.jdhodges.com/blog/local-llms-on-tool-calling-2026-pt1-local-lm/); as licenças foram conferidas com `ollama show <modelo> --license`.

| Modelo | Conversas certas | Tempo total | Download | Licença | O que deu errado |
|---|---|---|---|---|---|
| **`qwen3.5:4b`** | **15 de 15** | 17 min | 3,3 GB | Apache 2.0 | |
| `ministral-3:3b` | 13 de 15 | 26 min | 3,0 GB | Apache 2.0 | Duas marcações não chegaram ao fim: pedia a confirmação várias vezes. |
| `granite4.1:3b` | 12 de 15 | 12 min | 2,1 GB | Apache 2.0 | Pediu ao paciente o "ID do paciente" e tratou a recusa do aviso como reclamação. |
| `qwen3.5:2b` | 11 de 15 | 11 min | 2,7 GB | Apache 2.0 | Marcou e confirmou um horário que ninguém pediu. |
| `qwen3:4b` | interrompido | | 2,5 GB | Apache 2.0 | Mais de 4 minutos por resposta, acima do limite. |

A comparação usou a mesma versão do código para todos. Depois dela, o backend ganhou mais proteções. No código final, o `qwen3.5:4b` repetiu 15 de 15 na mesma máquina e passou em todos os testes com o modelo real no CI. O `granite4.1:3b`, o segundo mais rápido, voltou a falhar na marcação para o filho.

**Por que ele:**

- **Confiabilidade primeiro.** Foi o único que levou todos os pedidos ao resultado certo no banco: marcar, marcar para o filho, remarcar, cancelar e encaminhar para a clínica.
- **Português.** Responde em português correto e educado, com deslizes ocasionais ("foi remarcar com sucesso").
- **Ferramentas.** Escolhe a ferramenta certa e, quando erra um argumento, corrige com a explicação do backend.
- **Licença.** Apache 2.0, que permite uso comercial.
- **Tamanho.** Cabe num computador comum, sem placa de vídeo.

**Por que não o `qwen3.5:2b`,** que é 2 a 3 vezes mais rápido: pediram uma consulta às 14h, e ele reservou 14h e depois, por conta própria, reservou e confirmou também 9h. Desde então o backend recusa a confirmação feita na mesma mensagem da reserva, mas um modelo que troca o pedido do paciente não serve.

`qwen2.5:3b` ficou de fora porque a licença dele não permite uso comercial.

## Requisitos mínimos

| | Mínimo | Observação |
|---|---|---|
| Memória | 8 GB (16 GB recomendado) | O SQL Server usa cerca de 2 GB, e o modelo, cerca de 4 GB enquanto está carregado. |
| Processador | 4 núcleos | Sem placa de vídeo funciona, mas uma resposta com ferramentas leva dezenas de segundos. |
| Placa de vídeo | opcional | Recomendada para atender pacientes. No Docker Desktop, o mais simples é usar o [Ollama instalado no computador](#usar-o-ollama-instalado-no-computador). |
| Disco | 20 GB livres | A imagem do Ollama ocupa 8,6 GB (traz o suporte a placas de vídeo), a do SQL Server, 2,2 GB, e o modelo, 3,3 GB. |

## Subir com Docker

```bash
docker compose up -d --build
```

| Serviço | O que faz |
|---|---|
| `ollama` | Servidor do modelo. Volume `ollama-models` (os modelos sobrevivem a `docker compose down`), verificação de saúde e reinício automático. **Sem porta publicada:** o Ollama não tem senha, então só a rede interna do Docker chega até ele. |
| `ollama-model` | Baixa o modelo e termina. Se ele já está no volume, não baixa nada. Se a internet cair, tenta de novo até 5 vezes. |
| `api` | **Não espera o Ollama.** Sem ele, a API sobe e o resto do sistema funciona; só o chat responde 503. |

```bash
docker compose logs -f ollama-model        # acompanhar o download
docker compose ps                          # ollama deve estar "healthy"
docker compose run --rm ollama-model       # tentar o download de novo
docker compose down                        # parar (down -v apaga também o banco e os modelos)
```

### Rodar a API pelo Visual Studio

Abre a porta 11434 só para o seu computador (`127.0.0.1`):

```bash
docker compose -f docker-compose.yml -f docker-compose.ollama-port.yml up -d sqlserver ollama ollama-model
```

### Usar o Ollama instalado no computador

É o caminho mais simples para usar a placa de vídeo no Windows. Os containers do Ollama não sobem.

```bash
ollama pull qwen3.5:4b
docker compose -f docker-compose.yml -f docker-compose.ollama.yml up -d --build
```

## Verificar se está funcionando

`GET /health/ai` (só em Development): http://localhost:8080/health/ai.

| Situação | HTTP | Significado |
|---|---|---|
| `Ready` | 200 | O Ollama responde e o modelo configurado está instalado. |
| `ModelNotInstalled` | 503 | O Ollama responde, mas falta o modelo: ainda está baixando, ou o nome está errado. |
| `Unavailable` | 503 | O Ollama não respondeu em 5 segundos. |
| `Disabled` | 503 | `Ai:Enabled` está `false`. |

Direto no container: `docker exec clinicagent-ollama ollama list` (instalados) e `docker exec clinicagent-ollama ollama ps` (carregado na memória).

## Trocar de modelo

Não precisa recompilar. O modelo tem que aceitar ferramentas ("tools" na página dele em https://ollama.com/library).

- **Docker:** `AI_MODEL=<modelo>` no `.env` e `docker compose up -d`. O `ollama-model` baixa o novo.
- **Sem Docker:** `ollama pull <modelo>` e `dotnet user-secrets set "Ai:Model" "<modelo>"` em `src/ClinicAgent.API`.
- **Padrão do projeto:** mude em `appsettings.json` (o CI lê daqui) e no `docker-compose.yml`.

Antes de adotar um modelo, rode [os testes com o modelo real](#testes-com-o-modelo-real) com ele. Nomes terminados em `cloud` são recusados: eles rodam nos servidores do Ollama, e as mensagens dos pacientes sairiam do seu ambiente.

Para apagar um modelo antigo: `docker exec clinicagent-ollama ollama rm <modelo>`.

## Configuração

Seção `Ai` do `appsettings.json`. Por variável de ambiente, use `Ai__Model`, por exemplo. Valor inválido impede a API de subir, com a lista do que corrigir.

| Chave | Padrão | O que é |
|---|---|---|
| `Enabled` | `true` | `false` desliga a IA; o resto da API funciona. |
| `Provider` | `Ollama` | Único provedor desta versão. |
| `Endpoint` | `http://localhost:11434` | Endereço do Ollama. No Compose: `http://ollama:11434`. |
| `Model` | `qwen3.5:4b` | Modelo usado. |
| `Temperature` | `0` | 0 deixa a escolha das ferramentas o mais repetível possível. |
| `ContextTokens` | `8192` | Memória de trabalho. As regras e as ferramentas ocupam cerca de 2.500 tokens. Quando a conversa não cabe, o Ollama descarta o começo sem avisar. |
| `MaxOutputTokens` | `1024` | Tamanho máximo de cada resposta do modelo. |
| `Thinking` | `false` | Raciocínio antes de responder, nos modelos que têm. Muito mais lento em CPU. |
| `KeepAlive` | `30m` | Tempo que o modelo fica na memória sem uso. `-1` = sempre. |
| `MaxToolIterations` | `8` | Rodadas de ferramentas numa mesma mensagem. |
| `ConnectTimeoutSeconds` | `5` | Tempo para conectar ao Ollama. |

O tempo total de uma resposta, com as ferramentas, é `Assistant:ModelTimeoutSeconds` (240 s). O `docker-compose.yml` ainda define `OLLAMA_NUM_PARALLEL=1`: uma resposta por vez, e as outras esperam na fila.

## Quando algo falha

Uma operação que altera dados nunca é repetida automaticamente. O registro de cada operação e a verificação do estado real estão em [`assistente.md`](assistente.md#operações-que-alteram-dados-idempotência).

| Falha | O que acontece |
|---|---|
| Ollama fora do ar, modelo não instalado, tempo esgotado, resposta vazia ou cortada | 503 e turno `Failed`, com o motivo no log. A mesma mensagem (mesmo `messageId`) pode ser enviada de novo. |
| Qualquer uma delas **depois** de uma operação concluída | O paciente recebe um texto fixo, montado do que foi gravado. A operação não é refeita. |
| Argumento de ferramenta inválido | Recusado antes de executar, com a explicação e os valores que existem. O modelo pode corrigir na rodada seguinte. |
| Erro inesperado dentro de uma ferramenta | O estado real é verificado no banco. Sem conclusão, a conversa vai para a clínica. |
| Rodadas de ferramentas esgotadas | Texto fixo pedindo para o paciente reformular ou, se houve operação, contando o que foi gravado. |
| Ollama reiniciado | A mensagem seguinte já funciona, sem reiniciar a API. |

O log registra modelo, tempo, tokens e nomes das ferramentas. **Nunca** o texto da conversa, os argumentos ou o texto de erro do Ollama, que pode repetir o que o modelo escreveu.

## Testes com o modelo real

`tests/ClinicAgent.Tests/Integration/Ollama` conversa em português com o modelo, da rota HTTP até o banco. O texto do modelo varia, então os testes conferem o que ficou gravado, as ferramentas usadas e o que nunca pode aparecer na resposta. O relógio é fixo e cada teste cria o próprio banco: SQLite em memória ou, com `SQLSERVER_TEST_CONNECTION`, um banco `ClinicAgentTests_...` no SQL Server.

Com o Ollama acessível em `localhost:11434`, no cmd:

```bat
set OLLAMA_TEST_ENDPOINT=http://localhost:11434
dotnet test --filter "Category=Ollama" --logger "console;verbosity=detailed"
```

Outro modelo: `set OLLAMA_TEST_MODEL=<modelo>`. A conversa inteira aparece no resultado, com as ferramentas e o tempo de cada chamada. Sem `OLLAMA_TEST_ENDPOINT` eles aparecem como pulados. Todos os outros testes, sem o modelo: `dotnet test --filter "Category!=Ollama"`.

### No CI

O job `ollama-tests` sobe o Ollama e o SQL Server, usa o modelo do `appsettings.json` (guardado em cache entre execuções), espera o modelo gerar texto de verdade e roda todos esses testes. Lá eles **nunca são pulados**: sem o Ollama, falham. As conversas ficam no artefato `conversas-ollama`.

**Limites do runner:** as máquinas do GitHub não têm placa de vídeo, então o job leva de 12 a 35 minutos, conforme o processador sorteado, e tem limite de 90. Ele é separado do job principal, que continua rápido. O texto do modelo varia entre processadores, mesmo com temperatura 0, e o GitHub usa mais de um tipo; por isso os testes conferem o banco e aceitam que o paciente precise confirmar mais de uma vez. Se o tempo virar um problema, a saída é um [runner próprio](https://docs.github.com/actions/hosting-your-own-runners) com placa de vídeo, trocando só o `runs-on` do job, sem tirar testes.

## Limitações conhecidas

- **Lentidão sem placa de vídeo.** Em 4 núcleos de servidor (2,3 GHz), uma resposta simples leva de 5 a 20 segundos, e uma que usa duas ou três ferramentas, de 30 a 90. A primeira depois de ligar passou de 2 minutos, porque carrega o modelo. Serve para demonstração e desenvolvimento.
- **Uma conversa por vez.** Com `OLLAMA_NUM_PARALLEL=1`, pacientes simultâneos esperam na fila, e o tempo de espera conta no limite de 240 segundos.
- **O modelo às vezes inventa ids** ("apto-12345"), principalmente quando o contato tem mais de um paciente. Também já disse que reservou sem reservar. O backend só oferece as ferramentas que podem funcionar naquele momento, recusa o que for inválido, corrige a resposta e dá uma segunda chance ao modelo. Ainda assim, às vezes o paciente precisa confirmar de novo.
- **Às vezes pede uma confirmação a mais**, repete a saudação ou comenta um "ID" com o paciente. O id em si nunca aparece.
- **Marcar leva pelo menos duas mensagens do paciente:** o pedido e a confirmação depois da reserva. O backend exige isso.
- **O histórico é a memória do modelo.** Ele vê só as últimas `Assistant:MaxHistoryMessages` mensagens.
- **Conversas de teste não cobrem tudo.** Passar em todas mostra que os fluxos principais funcionam, não que o modelo acerta qualquer frase.

## Diagnosticar problemas

| Sintoma | O que verificar |
|---|---|
| Chat responde 503 | `GET /health/ai` diz se falta o Ollama ou o modelo. O motivo exato está em `docker logs clinicagent-api`. |
| `ModelNotInstalled` por muito tempo | `docker compose logs ollama-model`. Falhou? `docker compose run --rm ollama-model`. |
| "O modelo não terminou em 240 s" | Máquina lenta ou modelo grande. Veja `docker stats`, use a placa de vídeo ou um modelo menor. Se aumentar `Assistant:ModelTimeoutSeconds`, aumente também `Assistant:TurnLeaseSeconds`, que precisa ser maior. |
| Primeira resposta muito lenta | O modelo está sendo carregado na memória. `Ai:KeepAlive` define por quanto tempo ele fica. |
| Container `ollama` reinicia sozinho | Falta de memória. No Docker Desktop com WSL, aumente `memory` no `.wslconfig`. |
| Porta 11434 em uso | Já existe um Ollama instalado. Use o dele (`docker-compose.ollama.yml`) ou mude `OLLAMA_PORT`. |
| "não aceita ferramentas" no log | O modelo escolhido não serve para o assistente. |
| A API não sobe: "Configuração de IA inválida" | A mensagem lista cada valor a corrigir. |
