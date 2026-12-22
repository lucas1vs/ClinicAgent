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
- **Aceite do aviso de privacidade** (seção 12): sem ele registrado, o paciente não marca novas consultas. Confirmar, remarcar e cancelar uma consulta que já existe não depende dele.
- **CPF:** validado pelos dígitos verificadores e único em cada clínica (a mesma pessoa em duas clínicas tem dois cadastros separados). Se o CPF já tiver cadastro, a resposta é só "fale com a clínica", sem dizer de quem é.
- **Dependentes menores:** cadastrados pelo responsável já confirmado, sem e-mail próprio. Dependentes adultos aprovam pelo próprio WhatsApp (entra com a integração do WhatsApp).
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
- **Dependente adulto:** precisa aprovar o vínculo pelo próprio WhatsApp (`PatientContactAuthorization`: `Pending` → `Authorized`, `Rejected` ou `Revoked`).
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

- Dados de saúde são sensíveis. Na primeira conversa, antes de pedir o CPF, a IA envia o aviso abaixo e só continua se o paciente aceitar. O aceite fica registrado com data e hora.

  > Para agendar, vou precisar do seu nome, CPF e e-mail. Esses dados são usados só para identificar você e organizar seus atendimentos na {nome da clínica}, e ficam guardados com segurança. Você pode pedir a qualquer momento para ver, corrigir ou apagar seus dados. Podemos continuar?
- **O aceite vale para uma clínica só**, a que o aviso cita. A mesma pessoa em outra clínica precisa aceitar o aviso dela.
- **Cadastro que já existe sem aceite:** a equipe mostra o aviso ao paciente (ou ao responsável, se for menor) e registra o aceite dele. Vale a data do primeiro aceite; registrar de novo não a muda. Sem um "sim" do paciente, nada é registrado.
- **Dependente menor:** o aceite do responsável vale para ele no cadastro. Se o responsável ainda não aceitou, o do dependente também fica pendente e é registrado à parte.
- O assistente não registra aceite: se a marcação for recusada por isso, ele passa a conversa para a clínica.
- O CPF não aparece em logs nem nas mensagens enviadas à IA.
- Pedido de exclusão de dados: a IA registra e passa para a clínica, que conclui manualmente.
- **Etapa atual do assistente:** ele não pede CPF, nome nem e-mail (não há cadastro pelo canal), então o aviso acima ainda não é enviado; ele entra junto com o cadastro pelo canal. Como o paciente pode mandar dados por conta própria, CPF, e-mail e telefone são removidos das mensagens antes de gravar e antes de enviar à IA. O histórico de conversas (inclusive as que estão com a clínica) é apagado depois de 180 dias sem mensagens (configurável) ou a pedido, sempre por inteiro.
