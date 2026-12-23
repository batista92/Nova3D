# Nova3D — Roadmap até a v1.0

Atualizado em 2026-12-10. O histórico das Fases 1–7 (provas de conceito, gates
#1–#8 e releases v0.1–v0.3) está em
[Docs/history/ROADMAP-0.1-0.3.md](Docs/history/ROADMAP-0.1-0.3.md).

## Objetivo

> **Nova3D 1.0 é a versão com a qual lançamos publicamente um jogo 3D, feito em
> grande parte por agentes, que um jogador não reconheça como protótipo.**

O jogo que prova isso é o **jogo-âncora**: **Tracer Coast** (nome provisório),
um shmup 3D de helicóptero com rolagem vertical e visual militar estilizado
low-poly. Ele fica em repositório próprio (`TracerCoast`, ao lado deste) e
consome somente pacotes Nova3D. Escolhido em 2026-12-10, no lugar da ideia
inicial de exploração em terceira pessoa.
O city builder, motivo original da ferramenta, passa a ser o objetivo da 2.0.

## Regra que guia todas as fases

**O jogo-âncora dita as necessidades da ferramenta, não o contrário.**

Nada entra na Nova3D só porque está neste documento. Um item vira trabalho
quando o jogo-âncora precisa dele e o problema está registrado:

```text
lacuna encontrada no jogo-âncora
  → N3D-xxx com reprodução mínima e evidência (NOVA3D_EVALUATION_TEMPLATE.md)
  → owner: Game | Documentation | Nova3D.Core | Physics | UI | Templates | Upstream
  → se o owner é Nova3D: implementação + regressão + documentação juntas
  → pacote reconstruído e jogo-âncora retestado
```

O que é do jogo (câmera, regras, inimigos, progressão, identidade visual)
permanece no repositório do jogo, mesmo quando a IA o escreveu.

Os princípios das versões anteriores continuam valendo: não esconder MonoGame,
física e UI opcionais, ownership explícito, limites documentados e nenhuma
mudança no renderer sem rodar CityBenchmark e regressão visual.

## Estado atual

```text
v0.3.0                            PUBLICADA (pacotes locais + GitHub Release)
v0.4.0 (correções de UI do Gum)   PUBLICADA (pacotes locais + GitHub Release)
v0.4.1 (sombras no DesktopGL)     PUBLICADA (pacotes locais + GitHub Release)
v0.5.0 (lacunas do Tracer Coast)  PUBLICADA (pacotes locais + GitHub Release): instancing glTF, partículas,
                                  passe transparente, névoa/grading, IBL, água, áudio
G9.1d apresentação em jogos novos PENDENTE
Publicação no nuget.org           ADIADA desde a v0.3
Jogo-âncora (Tracer Coast)        ENCERRADO em 2026-12-23 no M5i (Nova3D 0.5.0-rc.1);
                                  lacunas abertas: água sem deslocamento/profundidade
                                  da cena, instancing de primitivas (F28)
```

Limites atuais que um jogo médio provavelmente vai cobrar (lista completa em
[Docs/AI_QUICKSTART.md](Docs/AI_QUICKSTART.md)):

- uma única `DirectionalLight`, sem luzes pontuais ou spot;
- alpha `BLEND` do glTF desenhado como opaco;
- nenhum sistema de partículas;
- fog, SSAO e color grading nunca implementados;
- animação com blend de no máximo dois clips, 48 joints e sem root motion;
- nenhuma navegação/pathfinding para inimigos.

São hipóteses, não compromissos: entram somente via N3D do jogo-âncora.

## Visão geral

```text
FASE 8  — Fechar v0.3.x e iniciar o jogo-âncora        ← em andamento
FASE 9  — Vertical slice do jogo-âncora                ← GATE #9
FASE 10 — v0.5 Completude visual e de personagem       (escopo definido pelo Gate #9)
FASE 11 — v0.6 Velocidade de iteração
FASE 12 — v0.7 Distribuição
FASE 13 — v1.0 e lançamento do jogo-âncora             ← GATE FINAL
```

As Fases 10–12 são hipóteses. A ordem e o conteúdo delas saem da lista de
lacunas produzida no Gate #9; revisar este documento ao fechar a Fase 9.

---

## Fase 8 — Fechar v0.3.x e iniciar o jogo-âncora

Objetivo: entregar o que já está pronto e transformar "e agora?" em um jogo
com brief escrito.

```text
8.1 — Release v0.4.0 (correções do Gum)               CONCLUÍDO
   número: 0.4.0 (API aditiva, nova dependência KernSmith e mudanças
   de comportamento no tema; ver Docs/compatibility-0.4.md)        CONCLUÍDO
   CHANGELOG [0.4.0]; cinco pacotes coordenados                    CONCLUÍDO
   validate.ps1 -WindowedSmoke + prepare-release.ps1               ver Docs/RELEASE_0.4.0.md
   tag e GitHub Release (tag em 36c4e3d, ver desvio no checklist)  CONCLUÍDO
   smoke em máquina limpa de um jogo --ui publicado                PENDENTE

8.2 — Brief do jogo-âncora                            CONCLUÍDO (aprovado em 2026-12-10)
   repositório externo via dotnet new nova3d --physics --ui --scene  CONCLUÍDO (TracerCoast, template 0.4.0)
   nome, gênero, loop principal e fantasia do jogador              CONCLUÍDO
   escopo do vertical slice (10 minutos jogáveis)                  CONCLUÍDO
   direção visual e fontes de assets (modelos, áudio, fontes)      CONCLUÍDO
   hardware-alvo e orçamento: 1080p 60 FPS, classe GTX 1050 Ti, < 2 GB  CONCLUÍDO
   necessidades esperadas da Nova3D (TracerCoast/NOVA3D_NEEDS.md)  CONCLUÍDO
   GAME_DESIGN.md preenchido e aprovado pelo product owner         CONCLUÍDO
   plano de desenvolvimento: TracerCoast/DEVELOPMENT_PLAN.md (M1–M6)

8.3 — G9.1d: apresentação em jogos novos              PENDENTE
   jogo 1: menus, settings e HUD do jogo-âncora
   jogo 2: jogo pequeno com estilo contrastante (1–2 dias de agente)
   PRESENTATION_REVIEW.md com capturas, resize e interação reais

8.4 — Organização                                     CONCLUÍDO
   ROADMAP enxuto com objetivo e regra de priorização
   histórico movido para Docs/history/

8.5 — Pendências antigas                              PLANEJADO
   checkpoint verde sobre a esfera (Marble3D, owner Unknown):
   reproduzir e classificar, ou encerrar como Game
```

Critério de saída: release publicada, G9.1d aprovado e brief do jogo-âncora
aprovado.

---

## Fase 9 — Vertical slice do jogo-âncora (Gate #9)

Objetivo: dez minutos jogáveis que pareçam um jogo, não uma demo técnica, e
uma lista honesta do que a Nova3D não entregou.

Entrega mínima no repositório do jogo:

```text
uma fase de 6–8 minutos com rolagem contínua, dois ambientes e um chefe
helicóptero do jogador e cerca de 5 tipos de inimigo, em GLB, com partes animadas
cenário destrutível: troca por modelo destruído, detritos e explosões
fase descrita em cenas e prefabs, não em código procedural
armas com upgrades, power-ups, pontuação e tela de resultado com recorde
menu, pausa, settings e HUD com identidade própria
música e SFX; settings, bindings e recorde persistentes
teclado e gamepad
publish executável dentro do orçamento de performance do 8.2
```

Evidência obrigatória:

- `PRESENTATION_REVIEW.md` com capturas na resolução-alvo e em janela menor;
- registro de contexto e intervenções humanas, no formato do Gate #5;
- todas as lacunas registradas como N3D-xxx, com owner;
- relatório de performance do slice no hardware-alvo;
- nenhuma cópia de código interno da Nova3D e nenhuma mudança ad hoc na toolkit.

**Gate #9:** aprovado quando o product owner joga o slice do começo ao fim e o
considera apresentável, e a lista de lacunas está priorizada. Essa lista
define o escopo das Fases 10–12.

---

## Fase 10 — v0.5 Completude visual e de personagem (hipótese)

Candidatos, a confirmar pelas N3D do Gate #9:

```text
Renderer
   luzes pontuais/spot com limite fixo documentado
   passe transparente ordenado (remove o limite do alpha BLEND)
   partículas instanciadas na GPU
   fog, SSAO e color grading no pipeline de post-FX

Personagem e gameplay reutilizável
   mais de dois clips em blend / máquina de estados simples
   root motion, se o jogo depender dele
   navegação para oponentes (provável módulo opcional, como física e UI)
```

Regras: cada item com sample ou cena de regressão, baseline visual, orçamento
no CityBenchmark e limites atualizados no AI_QUICKSTART. O que for política de
gameplay continua no jogo.

## Fase 11 — v0.6 Velocidade de iteração (hipótese)

```text
hot reload de cenas, prefabs e materiais em runtime
overlay de inspeção no jogo (nodes, bounds, estatísticas), opcional via Gum
cena do jogo-âncora como baseline visual e orçamento de performance no CI
```

Sem editor visual: o objetivo é encurtar o ciclo editar → ver, mantendo
cenas textuais e validáveis.

## Fase 12 — v0.7 Distribuição (hipótese)

```text
pacotes e CLI no nuget.org
smoke em Linux e macOS
presets de qualidade gráfica (resolução, fullscreen, vsync, sombras)
empacotamento para loja: ícone, metadados, crash log local
```

## Fase 13 — v1.0 e lançamento

```text
API pública congelada; política de semver e deprecação escrita
guia de migração 0.x → 1.0
jogo-âncora lançado publicamente (itch.io ou Steam)
postmortem: o que a IA fez sozinha, onde precisou de humano, custo de contexto
```

**Gate final:** jogo-âncora publicado usando somente pacotes Nova3D 1.0.

---

## O que não faremos sem evidência

- ECS genérico, editor visual, shader graph ou linguagem de script;
- wrappers que renomeiam tipos MonoGame ou controles Gum;
- funcionalidades para jogos hipotéticos, incluindo o city builder, antes
  da 1.0.

## Depois da 1.0

O city builder volta a ser o cliente principal e define a Nova3D 2.0:
simulação em larga escala, estradas, construção e UI densa sobre a base de
terreno, vegetação, instancing e CSM já validada pelo CityBenchmark.
