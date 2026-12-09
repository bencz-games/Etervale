# Revisão de desempenho — 2026-12-09

Revisão só de leitura, feita por sete agentes em paralelo (runtime nativo Vulkan, framework MonoGame C#, renderizador
CPU, shaders/GPU, cliente por quadro, carregamento/streaming, servidor/simulação), mais medições com
`--benchmark-render`. Os ganhos indicados pelos agentes são estimativas tiradas do código; só a seção "Medições" foi
medida. Nenhum arquivo de código foi alterado.

## 1. Medições (GTX 1050 Ti, 16 CPUs lógicas, Windows, 1920x1080)

Configuração: o `client-settings.json` do dono (sombra 8192 em 4 cascatas a cada quadro com PCSS, 4 sombras de
lâmpada x1024, TAA, SSR, volumétrica, GTAO + contact shadows, 32 luzes, bloom High), com **VSync desligado** e janela
1920x1080. Ricarten, câmera parada a 420 unidades. Máquina ociosa.

| Cena | FPS | Intervalo médio / p99 | Update | Draw (CPU) | Present | GPU dentro do Draw | + pós (Temporal, Exposure, Bloom, Display) |
|---|---|---|---|---|---|---|---|
| Meio-dia, 26 atores | 95 | 10,5 / 17,6 ms | 0,7 | 5,3 | 4,4 | 7,3 | ~2,4 |
| Meio-dia, 176 atores | 94 | 10,7 / 11,6 ms | 0,8 | 7,5 | 2,4 | 7,9 | ~2,4 |
| 23h, 176 atores | 85 | 11,7 / 12,7 ms | 0,8 | 8,9 | 2,0 | 8,9 | ~2,4 |

- **Os 60 FPS que aparecem no jogo vêm do VSync**: o arquivo do dono tem `verticalSync: true`, e o runtime usa FIFO
  com VSync ligado; num monitor de 60 Hz isso trava em 60. `maxFps` já é 0 (sem limite).
- Com VSync desligado, as cenas acima são **limitadas pela GPU por pouco**: o intervalo bate com GPU + pós
  (10,3 e 11,3 ms), com a CPU logo atrás (7,5–8,9 ms de Draw).
- A seção `Frame` de GPU do benchmark **não inclui** a cadeia de pós (ela roda em `ComposeScene`, fora de
  `RenderSection.Frame`); os totais de preset em `docs/client-settings.md` têm a mesma lacuna.
- O benchmark **não desenha o céu realista nem as nuvens** (`RenderBenchmarkProbe` não define `FieldSky`); no jogo,
  nuvens qualidade 3 custam ~2,7 ms de GPU a mais nesta placa (segundo a doc), em parte não atribuída a nenhuma seção.
- Sombras dominam a CPU: o sol custa 3,2 ms de CPU com 626 (meio-dia) a 1.333 (noite, com lâmpadas) draws de sombra;
  pré-passe 1,9 ms; opaco 1,8 ms; lâmpadas 1,3 ms.
- Uma rodada noturna feita com os agentes rodando deu 59 FPS (Draw 15 ms): era contenção da máquina, não o jogo.
  Algumas estimativas dos agentes partiram dela e devem ser lidas em proporção.

## 2. Achados por área

### 2.1 Framework MonoGame (C#) e runtime nativo — custo por draw

Os dois revisores chegaram, cada um por um caminho, às mesmas duas causas:

1. **A paleta de ossos é copiada elemento por elemento, duas vezes por draw de ator.**
   `SurfaceEffect.SetBonePalette` (`PristonShaderLibrary.cs:711`) → `EffectParameter.SetValue(Vector4[])`
   (`EffectParameter.cs:1211`, laço por elemento) → `ConstantBuffer.SetParameter` (`ConstantBuffer.cs:99-142`, um
   `Buffer.BlockCopy` de 16 bytes por elemento, 192 elementos por array, mesmo que o modelo use menos ossos). O cbuffer
   de vértice com pele tem ~6,5 KB (paleta atual + anterior) e ainda é copiado para o anel de uniforms nativo. As
   passadas de sombra nem leem a paleta anterior. Estimativa: 2,5–4 µs por troca de paleta, a maior parcela do custo
   por draw de ator.
   - Correção A (fork, só C#): armazenamento plano para arrays de vetores/matrizes e uma cópia única. Sem rebuild do
     runtime.
   - Correção B (jogo + shader, sem fork): todas as paletas num `StructuredBuffer` por quadro, com deslocamento por
     draw. Encolhe o cbuffer de 6,5 KB para ~0,4 KB e é pré-requisito para instanciar atores.
2. **O `dirty` do constant buffer nunca é limpo na origem.** `MGG_Buffer_SetData` marca o buffer
   (`MGG_Vulkan.cpp:5747`), mas `MGVK_BufferCopyAndFlush` limpa só o destino no anel (`:5680`). Resultado: todo draw
   reconstrói a chave de descriptor, procura o set, copia os dois cbuffers para o anel e religa, mesmo sem mudança;
   no lado C#, `ConstantBuffer.PlatformApply` chama `SetConstantBuffer` incondicionalmente (`ConstantBuffer.Native.cs:44`).
   Com ~2.000 draws isso passa de 10 MB por quadro no anel de 32 MB, e acima de 31 MB `MGVK_EnsureUniformSpace`
   submete no meio do quadro e espera a GPU (`:4536-4553`).
3. **Troca de pipeline religa tudo** (`MGG_Vulkan.cpp:4389-4412`): pipeline, viewport, scissor, blend, os dois sets e
   vertex buffers, mesmo quando o `VkPipeline` é o mesmo; `vkCmdBindIndexBuffer` em todo draw (`:4632`, `:4675`).
4. **Descriptor**: troca só de constantes refaz a busca completa (~20 FNV byte a byte + `std::multimap`)
   (`:3941-3956`, `:4064`); bastaria religar com o novo offset dinâmico.
5. **Criação de textura espera a GPU** (`MGVK_Texture_Create`, `:5986-5996` → `MGVK_ExecuteAndFreeCommandBuffer`,
   `vkWaitForFences` sob `transferMutex`), e cada `SetData` cria um staging buffer próprio (`:6259-6268`) e encerra o
   render pass. Causa provável dos picos de 8–25 ms ao fazer streaming.
6. **Swapchain** com 2 imagens e slots de quadro amarrados à contagem de imagens (`:2198-2200`, `:2255`); VSync
   desligado só usa IMMEDIATE, sem MAILBOX de reserva (`:2156-2180`), então em drivers sem IMMEDIATE (Wayland, MoltenVK)
   "VSync off" fica preso na taxa do monitor.
7. **Pipeline cache** vazio e nunca salvo (`:1717-1722`); a chave usa o uid do conjunto de alvos, então o mesmo
   shader/estado é recompilado por imagem da swapchain e por alvo de ping-pong.
8. Menores: `vkResetCommandBuffer` com `RELEASE_RESOURCES` todo quadro (`:2512-2525`); 16.384 descriptor sets alocados
   um a um por shader na carga (`:3894-3913`); todos os buffers estáticos em `CPU_TO_GPU` (`:5647`);
   `GCHandle.Alloc` por `SetData`; SpriteBatch reenvia o padrão de índices a cada flush.
9. Interop em si é barato (0,1–0,25 ms em 2.250 draws); não é a alavanca. Instanciamento já funciona de ponta a ponta
   (`DrawInstancedPrimitives` → `MGG_GraphicsDevice_DrawIndexedInstanced`), só não é usado pelo jogo.

### 2.2 Renderizador (CPU)

1. **Cada caster vai para toda cascata cuja caixa o contém**, não só para a fatia que o amostra
   (`PristonRenderer.Shadows.cs:142-153`, `PristonShadowCascades.cs:113-137`): ~5,4 draws de sombra por ator por
   quadro. Culling pela fatia (com margem de PCSS) cortaria 35–45% dos draws de sombra.
2. **Sem instanciamento**: sombra reenviada por cascata e por face de cubo. Amplificar por `SV_InstanceID` (um draw por
   caster para as cascatas que ele toca) e instanciar clones de ator (exige a paleta em `StructuredBuffer`).
3. **Sombras de lâmpada**: as 24 faces redesenham todo quadro enquanto qualquer lote com pele (incluindo props animados
   do cenário) toca a esfera; cada face testa todos os casters (`Shadows.cs:83-139`). Lista por lâmpada, pular faces
   sem caster, rodízio de duas lâmpadas por quadro.
4. **Política de cascatas**: cascatas 0–1 redesenham todo quadro em qualquer taxa (`PristonRenderer.cs:557-564`), então
   o 30 Hz do Low não economiza nada; com `shadowUpdateRate` 0 a lua nunca usa meia taxa (`:548`); as cascatas 2 e 3
   atualizam no mesmo quadro (`PristonShadowCascades.cs:98-107`), gerando pico periódico.
5. **A chave de ordenação ignora o pipeline** (`PristonMaterialRuntime.cs:47-52`): lotes estáticos, com pele e glTF
   (três efeitos) se intercalam pelo hash de textura, e cada troca religa tudo no runtime. Colocar efeito/técnica nos
   bits altos.
6. **Pré-passe** roda sempre que MSAA está desligado, mesmo no Low sem nenhum consumidor (`Drawing.cs:261-288`); e os
   lotes estáticos opacos poderiam ir em agregados por célula como já fazem as sombras estáticas.
7. Atualização de animação em uma thread (~1 ms com 176 atores); paralelizável por ator raiz.
8. Picos: o refresh de IBL faz 6 faces + SH + 5 níveis num quadro a cada 250 ms (`PristonRenderer.cs:652-659`).

### 2.3 Shaders e passes de GPU (estimativas em 1080p nesta placa)

| Mudança | Ganho estimado |
|---|---|
| `renderScale` (0,67–1,0) e depois upscaling temporal pelo TAA (não existe hoje) | -2,3 ms a 75%, -3 ms a 67% |
| Nuvens: marcha amortizada por tempo, não por quadro (`PristonPhysicalSky.cs:167-178`) | até -2 ms no jogo |
| Sombra do sol com teto 4096 no High/Ultra; cascata 1 fora da máscara de todo quadro; limpeza real de tile | -0,8 a -1,1 ms |
| Composição volumétrica: 16 taps com `exp` por pixel → gather + 1 tap (`Volumetric.fx:207-223`) | -0,4 a -0,5 ms |
| Céu sombreado em todo pixel e copiado; desenhar depois do pré-passe, com teste de profundidade | -0,3 a -0,4 ms |
| TAA escreve dois alvos HalfVector4 (um é só expansão); 9 `exp` iguais por pixel; LUT de display assada | -0,3 a -0,4 ms |
| PCSS: early-out na umbra, sampler de comparação no disco (`Shading.hlsli:124-155`) | -0,2 a -0,4 ms |
| GTAO: profundidade em meia resolução compartilhada, blur separável | -0,2 a -0,3 ms |
| Bloom Low de verdade (hoje só muda a mistura), histograma a cada 4x4 | ~-0,2 ms |
| Formato R11G11B10F para bloom (precisa entrada no fork) | -0,2 a -0,3 ms |

### 2.4 Cliente por quadro (HUD, cena, VFX, rede)

O código por quadro já é limpo (sem LINQ, closures ou formatação no caminho quente; rede decodifica fora da thread
principal). O que pesa no jogo real e não aparece no benchmark:

1. **HUD com uma textura por sprite**: o SpriteBatch faz flush a cada troca. Balões de fala e placas de loja alternam
   texturas a cada 6–16 px (`HudChatBubbles.cs` ~151-195): ~40 draws por balão, mais de mil num mercado; tooltip
   (`HudPainter.InfoBox`) ~100 draws. Reordenar os laços por textura agora, atlas de HUD depois.
2. **Âncoras de overlay forçam avaliação completa do esqueleto** (`GameScene.Chat.cs:43-64` → `TryGetBone` →
   `SampleSkeleton`), anulando a LOD de pose da multidão para placas de nome, balões e VFX presos a ossos. Projetar os
   pés primeiro e rejeitar fora da tela; ler `ShownPose()`; cachear o índice do osso.
3. **Orçamentos fixos pensados para 60 Hz**: presença 4 ms (`GameScene.cs:173-174`) e streaming 2 ms/32 passos; a 144
   FPS um quadro de rajada gasta 6 ms só nisso. Derivar do intervalo alvo.
4. **Finalização sem orçamento**: sons decodificados todos num quadro (`SkillSoundBank.cs` ~60-67, WAV reparseado na
   thread principal); centenas de `new Texture2D` de HUD no primeiro uso de uma janela (`HudSprites.cs`).
5. **Pacer**: `Thread.Sleep(ceil(ms))` arredonda para cima (jitter de 1–2 ms em limites altos); com VSync ligado e
   `maxFps` perto da taxa do monitor, dois limitadores brigam. Dormir até ~1,5 ms antes e girar; não limitar quando o
   VSync já limita.
6. GC padrão, sem modo de latência; build normal sem ReadyToRun (JIT no primeiro uso). Retrato do alvo usa MSAA 4x com
   `PreserveContents` e é limpo todo quadro. Volume de som definido todo quadro via P/Invoke.

### 2.5 Carregamento e streaming (picos e tempo de carga)

1. **Entrada no mundo síncrona na thread principal** (`GameScene.Fields.cs:139-150`): texturas decodificadas e com mips
   uma a uma. Entrar pelo `FieldResourceStreamer` atrás de uma tela de carga.
2. **Churn de GC / LOH**: `PristonMipChain.Build` cria duas cadeias `Vector4[]` (32 B/px) por textura mesmo em BMP
   opaco; o decoder clona cada BMP; vértices, faces e chaves são `record` de classe (centenas de milhares de objetos por
   campo). Suspeito principal dos picos de 25 ms e 8,5 ms (medir antes: contadores de GC por passo).
3. **Trabalho de CPU escondido nos passos de "upload"** (luz assada por face, coletor de sombra por triângulo, merges de
   malha com pele antes do primeiro yield, `ToArray` de todas as células de sombra): mover para a tarefa de preparação.
4. **Sem cache em disco**: texturas e malhas rederivadas a cada execução. O fork já mapeia DXT1/3/5 → BC1/BC3; um cache
   BC1/BC3 com mips assados ao lado do executável reduziria VRAM 4–8x e quase eliminaria o churn.
5. **Céu**: 35 perfis decodificados em série no início (2,1 s, 79,5 MB) — paralelo ou sob demanda.
6. Duas vagas de decodificação para o processo todo (`PristonTextureLoader.cs:18`); três renderizadores com três caches
   de textura e o ruído de nuvem 64³ regenerado em cada um; misses de caminho nunca cacheados em `AssetFiles`.

### 2.6 Servidor e simulação

O tick, a grade e o encoder já são bem otimizados. Os pontos que fazem o cliente engasgar ou travam todos:

1. **Qualquer mudança no inventário reenvia o inventário inteiro com os detalhes de cada item**
   (`PresenceEncoder.cs:1037-1047`): ~18 KiB por gole de poção com 60 itens. Enviar deltas.
2. **Status do dono reenviado inteiro a cada ponto de vida/mana/stamina** (`OwnerState.cs:130-137`): separar um pacote
   pequeno de vitais.
3. **Pumps de presença dividem o thread pool com PBKDF2 do login e SQLite síncrono**: uma onda de reconexão ou banco
   lento trava a presença de todos (viola a regra "o banco nunca trava sessões"). Fila limitada para hash e threads
   dedicadas para o SQLite.
4. **Início do tick com jitter no Windows** (`WorldTickService.cs:40-46`, `WaitOne` com o timer de 15,6 ms) e sem
   medição de atraso; espaçamento de snapshots de 35–65 ms em vez de 50.
5. GC do servidor com DATAS (padrão do .NET 9+); drops varridos por receptor a cada tick; visibilidade recalculada
   inteira por receptor a cada tick; movimento esperando na fila serial do handler da sessão.

## 3. Plano para passar de 60 FPS

### Etapa 0 — medir certo (antes de qualquer otimização)

- Total de GPU do benchmark incluindo a cadeia de pós; `FieldSky` no benchmark e uma seção para a atualização do céu.
- Separar no `Present` a espera do fence, `vkQueuePresentKHR` e `vkAcquireNextImageKHR`.
- Contadores de GC (gerações e `GC.GetTotalPauseDuration`) no F9, no relatório do benchmark e por passo de streaming.
- No F9 do jogo real: tempo de drenagem da presença, atualização remota, HUD (update/draw), VFX e draws do SpriteBatch.
- Um perfil de amostragem de um quadro de multidão para confirmar a divisão por draw (paleta, pipeline, descriptors).

### Etapa 1 — sem código

- **VSync desligado** (ou, num monitor de alta taxa, VSync ligado / MAILBOX) e `maxFps` no valor desejado: nas cenas
  medidas isso já dá 85–95 FPS nesta placa, mesmo com as opções no máximo.
- `shadowMapSize` 4096 no lugar de 8192 (~-1 ms de GPU com perda visual pequena).

### Etapa 2 — ganhos rápidos, risco baixo (alvo: ~120 FPS no High nesta placa)

CPU:
1. Cópia plana da paleta de ossos (fork, só C#) e paleta anterior fora das passadas de sombra.
2. Corrigir o `dirty` do cbuffer no runtime e não reenviar constantes inalteradas.
3. Runtime: não religar tudo quando o pipeline não muda; religar só o offset quando só as constantes mudam; cache do
   index buffer; flags de reset do command buffer.
4. Ordenar lotes por efeito/pipeline antes da textura.
5. Sombras de lâmpada: lista por lâmpada, pular faces sem caster, rodízio.
6. Política de cascatas: desencontrar cascatas 2 e 3, cascata 1 em quadros alternados, menos cascatas para a lua, taxa
   que vale de fato no Low.
7. Pré-passe só quando algum passe o consome.

GPU:
8. Teto 4096 para a sombra do sol, cascata 1 fora do "todo quadro", limpeza real de tile.
9. Composição volumétrica com gather, TAA com um alvo e pesos vindos da CPU, bloom Low de verdade, AO com profundidade em
   meia resolução.

Picos e cadência:
10. Criação de textura sem esperar a GPU e anel de staging por slot de quadro (fim dos picos de streaming).
11. Swapchain com 3 imagens, 2 quadros em voo fixos e MAILBOX de reserva.
12. Pacer dormir-e-girar; não limitar quando o VSync já limita.
13. Orçamentos de presença e streaming proporcionais ao intervalo alvo; sons e sprites de HUD com teto por quadro.
14. `SustainedLowLatency` em jogo; mip builder com uma cadeia e buffers reaproveitados; mais vagas de decodificação.
15. Pipeline cache persistido ao lado do executável, com chave por compatibilidade de render pass.

Cliente:
16. Laços de balão/tooltip por textura; overlays sem forçar o esqueleto.

### Etapa 3 — estruturais (alvo: 144+ FPS no High, crowds com custo sublinear)

- Paletas num `StructuredBuffer` por quadro (pré-requisito do instanciamento de atores).
- Culling de casters pela fatia da cascata (-35–45% dos draws de sombra).
- Instanciamento: amplificação das cascatas e faces por `SV_InstanceID`; clones de ator; agregados estáticos no
  pré-passe.
- `renderScale` + upscaling temporal + resolução dinâmica guiada pelo tempo de GPU.
- Nuvens amortizadas por tempo; céu desenhado com teste de profundidade; LUT de display assada.
- Animação em paralelo por ator raiz.
- Entrada no mundo assíncrona; céu sob demanda; ruído de nuvem uma vez; um cache de texturas compartilhado.
- HUD em atlas.

### Etapa 4 — longo prazo

- Cache de texturas BC1/BC3 (BC7/BC5 com extensão do fork) e buffers de campo assados.
- Export de "lista de draws" no runtime e gravação paralela de command buffers, se a CPU ainda for o limite.
- Servidor: deltas de inventário, pacote de vitais, espera de tick de alta resolução, fila para hash de login e threads
  dedicadas para SQLite, movimento fora da fila do handler, renovação escalonada de candidatos no encoder, DATAS
  desligado após A/B.

### Expectativa (estimada, a confirmar com o benchmark a cada etapa)

| Etapa | Multidão, opções do dono (VSync off) | High com sombra 4096 |
|---|---|---|
| Hoje | 85–94 FPS (GPU ~10–11 ms, CPU ~7,5–9 ms) | — (medir) |
| Após etapa 2 | ~100–110 (GPU passa a ser o limite) | ~120 |
| Após etapa 3 | 120+ com `renderScale` | 144+ |

No jogo real, somam-se as nuvens (até ~2,7 ms de GPU), HUD, rede e efeitos, que o benchmark não mede: por isso a
etapa 0 vem primeiro.
