# Regras de negócio do ClinicAgent (MVP)

Documento de referência para o desenvolvimento. Alinhado em 05/12/2026.
Quando uma regra mudar, atualize este arquivo no mesmo PR que muda o código.

## 1. Escopo do MVP

- **Uma clínica, um profissional.** O modelo de dados aceita até 2 consultórios no futuro, mas o MVP trabalha com um só.
- **Segmentos:** clínicas de estética, odontologia, massagem, consultórios médicos etc. O sistema usa os termos "serviço" e "profissional", não termos exclusivos da medicina.
- **Canal:** WhatsApp. O Telegram pode ser usado só para testes durante o desenvolvimento.
- **Papel da IA:** interpretar a mensagem e escolher a ação. Quem valida as regras e grava no banco é o código, nunca a IA.

## 2. Serviços

- Cada serviço tem **nome, duração e preço**. Ex.: limpeza de pele, 40 min, R$ 150,00.
- A IA só oferece um horário se o serviço inteiro couber nele.

## 3. Agenda e disponibilidade

- O **expediente fixo** do profissional fica cadastrado no sistema, por dia da semana, com intervalos. Ex.: seg a sex, 8h às 18h, almoço das 12h às 13h.
- O **Google Agenda** do profissional é a fonte da verdade para o que já está ocupado.
- **Horário livre** = expediente fixo, menos eventos existentes no Google Agenda, menos reservas e consultas ativas no sistema.
- Se a clínica bloquear um horário direto no Google Agenda, a IA deixa de oferecer esse horário.
- Toda consulta marcada vira um evento no Google Agenda, e o cancelamento remove o evento.
- Datas são gravadas em UTC e mostradas ao paciente no fuso da clínica (America/Sao_Paulo).

## 4. Agendamento

- **Antecedência mínima:** 5 horas.
- **Antecedência máxima:** 30 dias.
- **Dados obrigatórios para marcar:** nome, CPF e e-mail. O e-mail é confirmado com um código de 6 dígitos (válido por 5 minutos, até 5 tentativas erradas, reenvio a cada 1 minuto e no máximo 5 vezes) antes da primeira marcação. O paciente também recebe o convite do Google Agenda nesse e-mail.
- **CPF:** validado pelos dígitos verificadores e único em cada clínica (a mesma pessoa em duas clínicas tem dois cadastros separados). Se o CPF já tiver cadastro, a resposta é só "fale com a clínica", sem dizer de quem é.
- **Aceite do aviso de privacidade:** não é exigido para marcar, e marcar não vale como aceite (seção 12).
- **Dependentes menores:** cadastrados com o responsável legal já confirmado, sem e-mail próprio. Dependentes adultos aprovam pelo próprio WhatsApp (entra com a integração do WhatsApp).
- O CPF é guardado criptografado, com HMAC para busca, como já está no domínio.
- **Reserva temporária:** ao escolher um horário, a consulta nasce como `Pending` e o horário fica reservado por **30 minutos** aguardando a confirmação do paciente na conversa.
  - Se o paciente confirma, a consulta vira `Confirmed`.
  - Se não responde em 30 minutos, a consulta vira `Expired` e o horário volta a ficar livre.
- Um mesmo profissional não pode ter duas consultas ativas (`Pending` ou `Confirmed`) no mesmo horário. Isso já é garantido por índice único no banco.

## 5. Cancelamento e remarcação

- O paciente pode cancelar ou remarcar **até 4 horas antes** do início da consulta.
- O novo horário de uma remarcação também precisa respeitar a antecedência mínima de 5 horas.
- **Limite:** 2 remarcações **por paciente por dia**.
- Ao remarcar, a consulta antiga vira `Rescheduled` e a nova aponta para ela (`RescheduledFromAppointmentId`).
- Dentro das 4 horas finais, a IA não cancela nem remarca: ela informa a regra e passa a conversa para a clínica.

## 6. Cancelamento do dia pela clínica

Para quando o profissional tiver um imprevisto e não puder atender.

- A clínica pode **bloquear um dia inteiro** (ou um período do dia).
- Todas as consultas ativas do período são canceladas e o evento correspondente é removido do Google Agenda.
- Cada paciente afetado recebe uma mensagem no WhatsApp avisando do cancelamento e oferecendo novos horários.
- Essas remarcações **não contam** no limite de 2 por dia do paciente.
- Enquanto o bloqueio existir, a IA não oferece horários nesse período.

## 7. Lembrete

- O sistema envia um lembrete **24 horas antes** da consulta, pedindo que o paciente confirme ou cancele.
- Se o paciente cancelar pelo lembrete, valem as regras de cancelamento.
- Se o paciente não responder ao lembrete até o prazo de cancelamento (4 horas antes), a consulta **continua marcada** e fica sinalizada como "sem resposta" para a clínica acompanhar.
- Quem marcou a menos de 24 horas da consulta não recebe lembrete (acabou de confirmar).
- As rotinas automáticas rodam a cada minuto: expiram reservas de 30 minutos, enviam lembretes, sinalizam quem não respondeu e acertam no Google Agenda o que ficou pendente.

## 8. Família (dependentes)

- Um **titular** (pai, mãe ou responsável) pode cadastrar dependentes e marcar consultas para eles pelo próprio WhatsApp.
- **Dependente menor de idade:** não precisa de aprovação.
- **Responsável legal** (`PatientGuardianship`): é uma informação própria, separada da autorização para marcar. Quem pode marcar para um menor não é, só por isso, responsável legal por ele.
  - Informado no cadastro do dependente, com a relação (`Parent` ou `LegalGuardian`), ou depois, para menores já cadastrados.
  - Precisa ser um paciente adulto, com e-mail confirmado, da mesma clínica e dono do telefone usado no cadastro. O menor tem um responsável só, e ele não é trocado por rota (409).
  - Cadastros antigos não têm responsável: o sistema não presume quem é.
- **Dependente adulto:** precisa aprovar o vínculo pelo próprio WhatsApp (`PatientContactAuthorization`: `Pending` → `Authorized`, `Rejected` ou `Revoked`).
- **Pacientes com o mesmo nome no mesmo contato:** o assistente só marca quando o próprio contato deixou claro um único paciente, com nome e sobrenome. Se ele cita mais de um, se fica dúvida ou se o nome completo é igual, nada é marcado, e a conversa passa para a clínica. A equipe marca pela rota dela, porque escolhe o cadastro. Remarcar, confirmar e cancelar continuam funcionando, porque a consulta já diz quem é o paciente.
- Não existe plano comercial ou desconto para família no MVP; é só a funcionalidade de dependentes.

## 9. Pagamento

- Atendimento **somente particular**, sem convênio.
- A IA informa o preço do serviço e envia a **chave Pix da clínica** quando o paciente quiser pagar.
- O pagamento é **opcional** e **não condiciona** a marcação.
- Se o paciente enviar o comprovante, ele fica registrado na conversa e a clínica confere manualmente. O sistema não integra com banco nem provedor de pagamento no MVP.

## 10. Escopo das respostas da IA

- A IA responde **somente** sobre a clínica: serviços, preços, horários, endereço, preparo e cuidados informados pela clínica, agendamento e pagamento.
- Perguntas fora desse escopo são recusadas com educação, oferecendo ajuda com o que ela pode fazer.
- A IA **nunca** dá diagnóstico, receita ou orientação de saúde.
- As informações da clínica (FAQ, endereço, preparo) são cadastradas pela clínica; a IA não inventa respostas fora delas.

## 11. Passagem para atendimento humano

A IA passa a conversa para a clínica quando:

- O paciente descreve algo que parece **grave ou urgente** (dor intensa, sangramento, reação alérgica, complicação após procedimento, qualquer situação que exija avaliação presencial). A IA responde que isso precisa ser avaliado pela clínica e, se parecer emergência, orienta procurar atendimento de urgência.
- O paciente **pede para falar com uma pessoa**.
- O paciente faz uma **reclamação**.
- O pedido depende de uma exceção às regras (ex.: cancelar dentro das 4 horas finais).
- A IA não consegue entender o pedido depois de duas tentativas.

Enquanto a conversa estiver com um humano, a IA não responde naquela conversa.

Também passa para a clínica, sem depender da IA, quando o paciente pede a exclusão dos dados ou quando uma operação de agenda fica com resultado desconhecido (ver [`assistente.md`](assistente.md)). Ficam registrados o motivo, a data e hora da passagem e quem devolveu a conversa para a IA. Nesta etapa a clínica não é notificada da passagem.

## 12. Privacidade (LGPD)

O CPF não aparece em logs nem nas mensagens enviadas à IA. Pedido de exclusão de dados: a IA registra e passa para a clínica, que conclui manualmente.

O assistente ainda não coleta cadastro pela conversa. Como o paciente pode mandar dados por conta própria, CPF, e-mail e telefone são removidos das mensagens antes de gravar e antes de enviar à IA. O histórico de conversas (inclusive as que estão com a clínica) é apagado depois de 180 dias sem mensagens (configurável) ou a pedido, sempre por inteiro.

### Aviso por clínica, com versões

- Cada clínica tem o **próprio aviso**. O administrador publica o texto, e o sistema dá o número da versão, a data e o hash (SHA-256) do conteúdo.
- **Uma versão publicada não muda.** Alterar o texto é publicar outra versão. Só uma fica vigente, e as anteriores ficam guardadas.
- Se o texto de uma versão for alterado direto no banco, o hash não confere: ela deixa de ser apresentada e de aceitar respostas, e aparece com `contentIntact: false`. Na consulta da equipe os pacientes ficam como `NoticeCompromised`, inclusive quem já tinha aceitado: é um problema do aviso, não uma resposta do paciente. O histórico não muda, e a saída é publicar uma nova versão.
- Nenhum aviso é criado sozinho. **Enquanto a clínica não publicar o primeiro, nada é apresentado** e os pacientes aparecem sem aviso (`NoNotice`).
- Texto sugerido, para a clínica revisar e completar antes de publicar:

  > A {nome da clínica} usa seu nome, CPF, e-mail e telefone para identificar você e organizar seus atendimentos. Os dados ficam guardados com segurança. Você pode pedir a qualquer momento para ver, corrigir ou apagar seus dados.

### Manifestação do paciente

- **Só o paciente, ou o responsável legal do menor, aceita**, respondendo na conversa. A recepção e o administrador não registram aceite por ninguém, e cadastrar um paciente não cria aceite.
- O sistema anexa o texto oficial à resposta do assistente quando falta o aceite da versão vigente, e guarda que o apresentou. Se a conversa parar, a resposta vale quando o paciente voltar.
- **Aceite explícito:** "Li e aceito", "Eu aceito o aviso" e frases equivalentes de uma lista fechada. Só "aceito" ou "não aceito" vale apenas logo depois do aviso ou do lembrete, e se a mensagem tratou só disso. Se ela também ofereceu um horário, por exemplo, nada é registrado e o paciente recebe o lembrete.
- **Resposta ambígua** ("ok", "entendi", "sim", "talvez") não registra nada. Se veio logo depois do aviso, o paciente recebe um lembrete de como responder.
- **Recusa** ("Não aceito o aviso") não gera aceite. O aviso não é mostrado de novo por conta própria, e o paciente pode pedir para vê-lo e mudar de ideia. Cada recusa vira um registro próprio: uma nova apresentação, outra recusa ou um aceite posterior não a apaga.
- **O que fica registrado, no aceite e na recusa:** clínica, paciente, versão e hash do aviso, data e hora em UTC, quem respondeu e a relação com o paciente, canal e evidência (a frase do paciente, os ids da mensagem do aviso e da resposta, e um HMAC da mensagem original). O registro nunca é alterado e continua existindo depois que a conversa é apagada.
- **O aceite vale para uma clínica e uma versão.** Uma versão nova deixa o paciente pendente de novo, sem apagar o aceite anterior.
- **Não impede marcar.** Sem aceite o paciente marca normalmente e continua pendente. Marcar ou confirmar uma consulta não é aceite.

### Quem responde

- Quem responde é o adulto dono do telefone da conversa (o telefone com que ele foi cadastrado). Ele responde por si e pelos menores de quem é o responsável legal, com um registro para cada um.
- Outro adulto que só tem autorização para marcar não responde pelo menor.
- Se dois adultos foram cadastrados com o mesmo telefone, não dá para saber quem escreveu: ninguém é presumido, o aviso não é apresentado, e todos continuam pendentes.
  - O paciente recebe uma explicação, uma vez por versão do aviso, de que a clínica precisa confirmar a qual cadastro o atendimento pertence. A mensagem não cita nomes nem outros cadastros, e ele continua podendo marcar.
  - Se ele responder ao aviso ou pedir para vê-lo, a conversa vai para a equipe. O mesmo vale quando o telefone não é o de nenhum adulto cadastrado.
- Menor sem responsável legal informado continua pendente.

### Consulta pela equipe

Administrador e recepcionista veem, só da própria clínica: a situação de cada paciente (`Accepted`, `Pending`, `NoNotice` ou `NoticeCompromised`), o detalhe de cada um e a lista de pendentes. O detalhe separa três informações:

- **Situação** (`status`): se há aceite válido da versão vigente.
- **Última solicitação** (`lastRequest`): quando o aviso foi apresentado pela última vez, em qual versão, e se espera resposta (`Awaiting`), foi aceita ou recusada.
- **Histórico** (`history`): todos os aceites (`Acceptance`) e recusas (`Refusal`), do mais antigo para o mais novo, com data, versão, quem respondeu e evidência. Uma recusa no histórico não é o estado atual.

Com o aviso vigente adulterado, a lista de pendentes responde 409 até a clínica publicar uma nova versão. As rotas estão no [README](../README.md#aviso-de-privacidade).

### Registros antigos

A coluna `Patients.PrivacyAcceptedAt` guardava só uma data, preenchida no cadastro pela equipe. Ela não diz qual texto foi mostrado, quem respondeu nem como, então é um **registro legado não comprovado**: a data é mantida e aparece como `unprovenLegacyRecordAt`, mas não vale como aceite, não foi convertida em um, e o paciente fica pendente até responder.
