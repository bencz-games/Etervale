# Plano de melhorias — 2026-12-10

Continua a [revisão de 2026-12-09](../2026-12-09/performance.md) a partir do estado do código depois dos commits até
`941aa16`. Junta o que a revisão levantou e ainda falta, os custos medidos hoje e as capacidades da placa de
desenvolvimento, e ordena o trabalho pelas dependências técnicas: um item só vem depois do que ele usa.

## 1. Ponto de partida

### Medido (GTX 1050 Ti, 1920x1080, Ricarten, 600 atores, meio-dia, opções do dono, VSync desligado)

79,5 FPS, 12,28 ms de GPU por quadro (média de duas rodadas), limitado pela GPU. CPU: update 2,6 ms, draw 3,1 ms; a
800x600 o caminho de CPU passa de 220 FPS.

Custo de cada recurso, desligando um por vez (o total de GPU é a única medida confiável: os tempos por seção se
sobrepõem porque a GPU executa passes vizinhos ao mesmo tempo):

| Recurso | Custo | FPS sem ele |
|---|---|---|
| Luz volumétrica | 1,19 ms | 87,7 |
| Atlas de sombra 8192 (contra 4096) | 1,26 ms | medido antes |
| Nuvens qualidade 3 (contra 1) | 0,77 ms | 84,6 |
| IBL | 0,49 ms | 82,6 |
| GTAO | 0,44 ms | 82,3 |
| PCSS (contra PCF) | 0,44 ms | 82,3 |
| Bloom | 0,34 ms | 81,6 |
| Contact shadows | 0,21 ms | 80,8 |
| Sharpening, SSR (sem superfície lisa na cena), color grading | ~0 | — |

Também medido e descartado: largura de banda de textura não limita a GPU (bias de mip +2 deixou o passe opaco igual,
2,49 contra 2,47 ms), por isso o cache de texturas BC não ganha tempo de quadro e a VRAM usada (1 GB de 4) não aperta;
gravação paralela de command buffers só reduz a CPU, que não é o limite; o JIT e o runtime async do .NET 11 empataram.

### Capacidades Vulkan da placa (driver 581.57)

Tem: descriptor indexing (bindless), buffer device address, `draw_indirect_count`, `multi_draw`, dynamic rendering,
synchronization2, timeline semaphores, `memory_budget`, subgroups, float16.
Não tem: ray query, acceleration structure, ray tracing pipeline, fragment shading rate (VRS), mesh shaders.

## 2. Ordem e por quê

1. **Fase 1 vem primeiro** porque cada item é local a um passe, independente dos outros, e ganha nesta placa já.
2. **A Fase 2 vem antes do ray tracing** porque o ray tracing usa exatamente o que ela constrói: a geometria do campo em
   buffers únicos (as BLAS são montadas a partir deles), o acesso bindless aos materiais (um raio pode atingir qualquer
   material, sem troca de descriptor) e os buffers de instâncias por quadro (a TLAS sai deles).
3. **A pele em compute (3c) precede as BLAS dos atores**, que precisam dos vértices já posados.
4. **A gravação paralela de command buffers sai do plano**: a Fase 2 tira o custo por draw da CPU, que era o que ela
   atacaria.

## 3. Fases

### Fase 1 — passes de GPU nesta placa (sem perda de qualidade)

Cada item: A/B de benchmark alternado, as 48 capturas de clima comparadas pixel a pixel e recortes ampliados onde a
imagem muda (sombras em ângulo rasante, céu, folhagem).

1. **Volumétrica (1,19 ms).** A composição faz 16 leituras com `exp` por pixel em resolução cheia; trocar por um
   upsample bilateral de 4 taps com pesos de profundidade, e medir a marcha e o acúmulo separadamente.
2. **IBL (0,49 ms).** Medir o refresh (6 faces, SH, 5 níveis a cada 250 ms, um pico) separado da amostragem por pixel;
   espalhar o refresh por vários quadros.
3. **GTAO (0,44 ms).** Profundidade em meia resolução compartilhada e blur separável.
4. **PCSS (0,44 ms).** Busca de bloqueadores com `GatherRed` (4 texels por leitura) no lugar das leituras pontuais;
   o disco de 16 amostras fica (não há corte exato, medido antes).
5. **Bloom (0,34 ms).** Formato R11G11B10F (entrada nova no fork) e Low de verdade com menos níveis.
6. **Contact shadows (0,21 ms).** Passos e alcance pela distância da câmera.
7. **Nuvens (0,77 ms na qualidade 3).** Só o que for idêntico nas capturas do céu (o dono não aceita grão): por
   exemplo, pular a marcha onde a cobertura é zero.
8. **Resolução dinâmica** guiada pelo tempo de GPU medido, sobre o `RenderScale` que já existe, opcional.

### Fase 2 — renderização dirigida pela GPU (funciona nesta placa)

1. **Fork: draws indiretos** — `DrawIndexedIndirect` e multi-draw com contagem vinda de buffer
   (`vkCmdDrawIndexedIndirectCount`), argumentos num buffer UAV escrito por compute (o fork já tem compute, UAV e
   structured buffers: issues 005 e 006).
2. **Fork: texturas bindless** — um array de texturas por descriptor indexing e o índice do material vindo do draw;
   capability reportada pelo device (`MGG_GraphicsDevice_GetCaps`, issue 027).
3. **Geometria do campo em buffers únicos** — os lotes estáticos de cada estágio num vertex/index buffer só, com tabela
   de lotes (offset, contagem, material, caixa).
4. **Culling na GPU** — compute de frustum e oclusão contra uma pirâmide de profundidade (Hi-Z) do quadro anterior,
   primeiro para a geometria estática do passe opaco e do pré-passe, depois para as cascatas de sombra.
5. **Atores por instância indireta** — o atlas de paletas (079cc73) já dá a cada ator sua pose num buffer; o draw do
   ator vira uma entrada na lista indireta.

### Fase 3 — ray tracing (placas RTX, RDNA2 ou mais novas, Arc)

1. **Ambiente de validação sem a placa** — o driver Vulkan por software do Mesa (lavapipe) implementa ray query; rodar as
   capturas e os testes de RT por ele (lento, mas exato). Requer baixar um build do Mesa para Windows: pedir ao dono.
2. **Fork: acceleration structures e ray query** — `VK_KHR_acceleration_structure`, `VK_KHR_ray_query`,
   `VK_KHR_spirv_1_4`, buffer device address; API para montar e atualizar BLAS e TLAS; capability no device. O lado do
   processador de shaders (shader model 6.5) já existe (issue 008).
3. **Pele em compute** — vértices posados num buffer por ator, lidos pelas BLAS (e pelo raster no lugar da pele no
   vertex shader).
4. **Efeitos, em ordem de valor**: sombras do sol por raio (penumbra física, sem cascatas nem acne), AO por raio,
   reflexos por raio no lugar do SSR, e por último iluminação global por sondas (DDGI).
5. **Preset Ultra RT**, ligado só com a capability; os caminhos atuais ficam como fallback.

VRS e mesh shaders: só entram se o lavapipe os expuser para validação; sem isso não há como testar antes do commit.

### Fase 4 — carregamento e sobras

1. Buffers de campo assados ao lado do executável (a geometria da Fase 2.3 pronta em disco), entrada no mundo mais rápida.
2. Servidor: movimento fora da fila serial do handler da sessão, renovação escalonada de candidatos no encoder, A/B do
   GC (DATAS).
3. Itens de zero alocação restantes (strings do HUD, fila de pacotes).
