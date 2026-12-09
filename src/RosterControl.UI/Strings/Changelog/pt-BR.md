# Novidades

As notas das versões recentes em português. Versões que não estão aqui aparecem em inglês (CHANGELOG.md).

## 1.17.0

- **Suas partidas** — adicione seu Riot ID e sua região em *Configurações → Conta da Riot* (sem senha nem login da Riot) e a nova página **Histórico de partidas** lista suas partidas recentes de ranqueada solo/duo, ranqueada flex, escolha alternada e ARAM: o resultado, seu campeão, KDA, CS, itens, runas e oponente de rota, com o placar completo a um clique. Um resumo mostra seu histórico, seu KDA médio e seus campeões mais jogados, e você pode filtrar por fila, rota e campeão. As partidas são atualizadas quando o app abre, quando você toca em *Atualizar* e, no Windows, alguns minutos depois de uma partida terminar se a integração com o cliente do LoL estiver ativada.
- **Seu próprio histórico em todo lugar** — a página de um campeão mostra suas partidas de Summoner's Rift e de ARAM separadas, os cards do elenco mostram quantas partidas você jogou com cada campeão naquela rota, e Confrontos, Counters e Draft mostram seu histórico contra os inimigos. Elencos sugere campeões que você joga ou em que tem maestria alta e que ainda não estão no elenco. Partidas de ARAM nunca contam para suas estatísticas de Summoner's Rift.
- **Linha do tempo de cada partida** — abrir uma partida no Histórico de partidas carrega a linha do tempo dela (só então, e uma vez): seu CS e seu ouro contra o oponente de rota aos 10 e 15 minutos, sua vantagem de ouro minuto a minuto, sua ordem de habilidades e seus itens na ordem em que você comprou.
- **Elo** — uma nova página em *Meu histórico* mostra seu elo atual e o gráfico dos seus PDL ao longo do tempo. A Riot só informa seu elo atual, então o histórico começa quando você conecta sua conta; promoções e rebaixamentos também aparecem em Notificações. Uma mudança de PDL feita de várias partidas jogadas com o app fechado avisa isso (“+48 PDL · em 3 partidas”). Cada uma dessas partidas recebe uma parte estimada pelos seus ganhos e perdas típicos, marcada com *, para que o gráfico e o Histórico de partidas continuem mostrando os PDL partida a partida. Seus ganhos e perdas típicos são a mediana das suas próprias mudanças de uma só partida, sem contar vitórias dobradas nem derrotas sem custo. Uma mudança que não se encaixa é marcada com o que pode causá-la (proteção do preenchimento automático, um aliado que sai da partida, um dodge, perda por inatividade), porque a Riot não informa quais partidas foram protegidas. Uma queda de nível (a Riot então coloca você com 25, 50 ou 75 PDL), a perda por inatividade e uma nova temporada aparecem como tais.
- **Os backups guardam seu histórico** — com uma conta Riot vinculada, os backups (arquivos, os diários e os enviados por código) também levam a conta com o histórico de PDL e as metas. A Riot só informa seu elo atual, então o histórico não poderia ser baixado de novo em outro PC ou no iPhone. Restaurar um backup os substitui no dispositivo.
- **Overlays de live** — no Windows, com uma conta Riot vinculada, *Overlays de live* oferece dois overlays ao vivo para o OBS: um contador de vitórias e derrotas (a partir de quando você toca em *Zerar para 0-0*, com um rótulo opcional como “Hoje”, as filas que você escolher e remakes nunca contados) e um emblema de elo com o brasão de elo da própria Riot, seu nome ou o nome do seu canal e as estatísticas que você escolher (V-D da temporada, variação de PDL de hoje, KDA, CS por minuto, principais campeões). Adicione cada um ao OBS como fonte Navegador com um link que você copia; a página mostra os passos. Eles se atualizam sozinhos, e o contador assim que a partida termina se a integração com o cliente do LoL estiver ligada. Personalize o visual (barra, cartão ou grande, cores, fonte, tamanho) e permita o OBS em um segundo PC da sua rede para setups de live com dois PCs. Cada um pode ficar na tela ou aparecer de vez em quando (pelo tempo que quiser, a cada poucos minutos e quando muda), entrando e saindo com as transições que você escolher: esmaecer, deslizes, zoom, salto, virar, desfoque ou revelar, uma ao acaso se escolher várias. Durante uma partida, eles também podem mostrar o campeão que você está jogando, como ícone ou com a splash art da sua skin (com a integração com o cliente do LoL ativada).
- **Notificações** — o sino na barra de título guarda no seu dispositivo resumos das partidas (“Vitória de Ahri, 8/2/10, sua 4ª vitória contra Zed. 3 vitórias seguidas.”), mudanças de elo, um patch novo, uma atualização do app e atualizações da Riot que falharam. Depois de um tempo fora, as partidas mais recentes ganham um resumo cada e o resto, uma linha só. Clique em uma para abri-la.
- **A barra lateral em grupos** — *Preparação* (Elencos, Counters, Draft, Escolha aleatória), *Meu histórico* (Histórico de partidas, Elo) e *Biblioteca* (Campeões, Itens, Runas, Estatísticas dos campeões); o menu Mais do iPhone segue os mesmos grupos.
- **Análises** — uma nova página em *Meu histórico*: sua forma (taxa de vitória nas últimas 20 partidas e partidas por semana), seus campeões (histórico, KDA, CS por minuto), quando você joga (por dia da semana, hora do dia e partida da sessão), e suas rotas e oponentes de rota, cada gráfico com uma conclusão em uma linha. Uma lista Jogou com mostra quem esteve no seu time em duas ou mais partidas e o histórico de vocês juntos; clique em um para ver essas partidas.
- **Metas** — defina um elo para alcançar (com as partidas que faltam na sua taxa de vitória recente), uma estatística ou uma taxa de vitória nas últimas partidas (de um campeão, rota ou fila, se quiser), ou um hábito de jogo (no máximo tantas partidas por dia, ou parar depois de tantas derrotas). Progresso e gráfico na página Elo, um resumo em Análises e um aviso quando um hábito escapa.
- **Calendário e suas próprias builds** — o Histórico de partidas mostra um calendário dos dias em que você jogou, verde para os dias de vitória e vermelho para os de derrota; clique em um dia para ver as partidas dele. A aba Builds de um campeão mostra o que você realmente montou nas suas partidas, com seu histórico, e *Salvar como build* guarda uma.
- **Privacidade** — suas partidas vêm da Riot pelo servidor do Roster Control, que guarda cada partida que baixa (os Riot IDs dos jogadores, campeões e resultados) para baixá-la só uma vez, e nunca registra quem pediu. Remover a conta nas Configurações apaga as partidas salvas no seu dispositivo. O site agora tem Termos de Serviço, e a política de privacidade inclui os Riot IDs. Um jogador pode pedir que o Riot ID dele seja tirado das partidas do servidor: ele é substituído por “Removido pelo usuário”.
- Campeões cuja arte larga a Riot não publica, como Fiddlesticks, agora mostram a arte normal na página do campeão e na Escolha aleatória em vez de um espaço vazio.

## 1.16.0

- **O Draft acompanha o cliente do LoL (Windows)** — ative *Configurações → Integração com o cliente do LoL* (fica desativada até você ativar; o app pergunta uma vez) e a página Draft se preenche sozinha com a sua seleção de campeões: escolhas, banimentos, as rotas do seu time, os campeões que seus aliados estão mostrando (esmaecidos) e trocas de ordem, de rota e de campeão. Quando uma seleção de campeões começa, a página Draft pergunta se deve acompanhá-la; nas outras páginas, um aviso oferece abri-la. Clique em um aliado para ver as melhores opções para a rota dele entre todos os campeões, e em você para voltar ao seu pool. Só contam os drafts de Summoner's Rift (ranqueadas, normal com draft, Clash); ARAM e os outros modos são ignorados. Ele só lê: o Roster Control nunca clica nem muda nada no cliente, e nada sai do seu PC.

## 1.15.1

- **Roster Control no iPhone e no iPad** — o app já está na App Store, grátis (iOS 15 ou posterior). Para levar seu elenco, envie-o com um código de compartilhamento (*Compartilhar…* no menu do elenco) e escaneie o QR code com a câmera do iPhone, ou envie todos os seus dados com *Configurações → Backup e restauração → Enviar com um código…*. No iPhone e no iPad, as gorjetas em *Configurações → Apoiar o desenvolvimento* já estão disponíveis.

## 1.15.0

- **Gorjetas no iPhone e no iPad** — *Configurações → Apoiar o desenvolvimento* agora oferece uma gorjeta pequena, média ou grande pela App Store. Gorjetas não desbloqueiam nada: tudo continua gratuito. No Windows, continua abrindo o GitHub Sponsors.

## 1.14.1

- **Celulares e tablets** — textos que passavam da borda direita da tela agora quebram linha (o aviso de dano do Draft, as partidas e a variação da aba Meta, a nota do OP.GG em Counters e a linha de patrocínio nas Configurações), e a prioridade de um card do elenco é abreviada em vez de ficar por baixo da taxa de vitória. Remover um ban ou um inimigo não esconde mais o campeão atrás de um botão × grande, as datas do gráfico Meta não se sobrepõem mais em chinês, japonês e coreano, e abrir um campeão na aba Meta rola as abas até ela.
- **Idiomas** — os grupos por rota de um novo elenco (Topo, Selva etc.) recebem nomes no idioma do app, e os rótulos *esperado* e *geral* do Draft agora são traduzidos.

## 1.14.0

- **Idiomas** — o Roster Control agora fala inglês (EUA e Reino Unido), espanhol (Espanha e América Latina), português do Brasil, francês, coreano, chinês simplificado e tradicional, e japonês. Ele começa no idioma do seu dispositivo (em inglês se não for um destes); mude em *Configurações → Exibição → Idioma*. Os nomes e descrições de campeões, itens, runas e habilidades vêm no mesmo idioma, com as traduções oficiais da Riot, e a busca por nomes e apelidos em inglês continua funcionando.
- **Enviar feedback** — *Enviar feedback…*, no fim das Configurações, relata um bug ou sugere uma ideia. Ele vira uma issue na página do projeto no GitHub que você pode acompanhar, com a versão do app e o dispositivo anexados. Você pode incluir o log recente do app (sem seu nome e suas pastas) e um e-mail para resposta, que fica privado e nunca aparece no GitHub.

## 1.13.0

- **Compartilhe com um código** — *Compartilhar…* no menu do elenco agora tem **Gerar um código**: um código como `K7QM-4XPA` (e um QR code) que um amigo, ou você em outro computador, insere com *Inserir um código de compartilhamento…* no menu do elenco para adicionar o elenco. Um código funciona uma vez, por 30 minutos. O conteúdo é criptografado no seu computador com o código como chave, então o servidor nunca vê o código nem nada que consiga ler. Compartilhar um arquivo continua funcionando como antes.
- **Leve tudo para outro dispositivo** — *Configurações → Backup e restauração → Enviar com um código…* envia todos os seus dados do mesmo jeito. Ao inserir o código no outro dispositivo, ele pergunta antes de substituir os dados de lá e salva um backup de segurança primeiro.

## 1.12.2

- **Adicionar campeões a um grupo** — clicar em um campeão que já está no grupo o remove de novo, para corrigir um clique errado no seletor. Os campeões que já estão no grupo ficam destacados.
- O menu de clique direito de um card do elenco mostra uma marca ao lado da prioridade atual.

## 1.12.1

- A variação sob a taxa de vitória da aba Meta mostra centésimos de ponto, como o gráfico: uma alta de 0,03 ponto não aparece mais como "Sem mudança".

## 1.12.0

- **Janelas estreitas** — a janela agora pode ficar tão pequena quanto 420 × 520, para ficar ao lado do jogo ou num canto da tela. As páginas se reorganizam: abaixo de 1100 pixels de largura a barra lateral vira uma fileira de ícones, e abaixo de 600 as abas vão para baixo, as colunas se empilham e os painéis laterais abrem a partir da parte de baixo.
- **O gráfico da aba Meta aproxima** — as taxas de vitória costumam variar em décimos de ponto, então o gráfico agora se ajusta ao tamanho da mudança e o movimento fica visível. Uma taxa que não mudou mantém a escala mais ampla com a linha de 50%.
- **Variação no gráfico inteiro** — a variação sob a taxa de vitória agora é desde o primeiro dia mostrado (até 30 dias), não desde ontem. Ela diz "Sem mudança" quando arredonda para zero, e as quedas aparecem em vermelho (antes apareciam em verde).
- A primeira data do gráfico não se sobrepõe mais à porcentagem de baixo.
- **Escolha aleatória** sorteia entre todos os campeões quando nenhum dos seus grupos tem campeões ainda, e volta aos grupos assim que você adiciona alguns.
