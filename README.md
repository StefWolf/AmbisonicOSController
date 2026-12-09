# Ambisonic Note

Componente Unity que toca uma nota no **REAPER** e (opcionalmente) posiciona o som no espaço ambisonic, através da ponte Python `osc_bridge_ambisonics_ids_ate_120.py`.

```
Unity (AmbisonicNote) ──OSC/UDP──► ponte Python (Mac) ──► REAPER: MIDI (nota) + IEM StereoEncoder (posição)
```

## Instalação em outro projeto Unity (via link do GitHub)

O componente é distribuído como pacote do Unity Package Manager, na pasta [`Packages/com.akcit.ambisonic-osc`](Packages/com.akcit.ambisonic-osc).

1. No Unity, abra **Window › Package Manager**.
2. Clique em **+ › Install package from git URL...**
3. Cole o link:

```
https://github.com/StefWolf/AmbisonicOSController.git?path=/Packages/com.akcit.ambisonic-osc
```

Ou adicione direto em `Packages/manifest.json` do outro projeto:

```json
"com.akcit.ambisonic-osc": "https://github.com/StefWolf/AmbisonicOSController.git?path=/Packages/com.akcit.ambisonic-osc"
```

Para fixar uma versão, acrescente uma tag no fim do link (ex.: `...ambisonic-osc#v1.0.0`).

Requisitos: Unity 6 (6000.0+), **Git** e **Git LFS** instalados na máquina (o modelo e as texturas do sample estão em LFS: rode `git lfs install` uma vez).

### Sample "Morcego"

No Package Manager, selecione **Ambisonic OSC Controller › aba Samples › Morcego › Import**. Os arquivos são copiados para `Assets/Samples/Ambisonic OSC Controller/<versão>/Morcego/`:

| Pasta | Conteúdo |
|---|---|
| `Prefabs/User.prefab` | Usuário-morcego com câmera (centro do ouvinte) |
| `Models/` | `BatUserOSCFramework.fbx`, materiais e texturas do morcego |
| `Materials/` | `Sound1..8.mat`, materiais das fontes sonoras |

O sample usa **URP** (shader Lit e câmera URP). Em projetos com outro pipeline, os materiais aparecem rosa e precisam ser convertidos.

### Sample "Cena Orbital"

Cena pronta com 8 fontes sonoras (`Sound1..8`, cada uma com `AmbisonicNote`) orbitando o usuário-morcego e tocando notas no REAPER em intervalos. **Importe antes o sample "Morcego"**: a cena usa o prefab `User` e os materiais `Sound1..8` dele. Abra `Scenes/CenaOrbital.unity`.

| Pasta | Conteúdo |
|---|---|
| `Scenes/CenaOrbital.unity` | A cena de exemplo |
| `Scripts/Orbitar.cs` | Faz um objeto orbitar um centro (raio, altura e velocidade no Inspector) |
| `Scripts/Temporizador.cs` | Dispara um `UnityEvent` a cada X segundos |
| `Scripts/TestAmbisonicNote.cs` | Métodos públicos que chamam `SendNoteOn`, `SendNoteOff` e `SendNoteWithPosition` do `AmbisonicNote` |
| `Settings/SampleSceneProfile.asset` | Volume profile (URP) da cena |

> **Para quem mantém este repositório:** os originais ficam em `Assets/Prefabs`, `Assets/Models`, `Assets/Materials`, `Assets/Script`, `Assets/Scenes/SampleScene.unity` e `Assets/Settings/SampleSceneProfile.asset`; as cópias distribuídas ficam em `Packages/com.akcit.ambisonic-osc/Samples~/Morcego` e `Samples~/CenaOrbital`. Ao alterar um original, copie-o de novo (com o `.meta`) para o sample. Não clique em *Import* do sample neste projeto (os GUIDs são os mesmos dos originais).

## Arquivos do pacote

| Arquivo | Função |
|---|---|
| `Runtime/AmbisonicNote.cs` | O componente (assembly `ImmersiveAudio.Osc`) |
| `Editor/AmbisonicNoteEditor.cs` | Inspector visual (assembly `ImmersiveAudio.Osc.Editor`, só no Editor) |

Se o projeto que usa o componente tiver seus próprios assembly definitions (`.asmdef`), adicione a referência a `ImmersiveAudio.Osc`.

## Como aplicar no cenário

1. Selecione o objeto que **emite o som** (ex.: uma esfera) e adicione **Add Component › Ambisonic › Ambisonic Note**.
2. Defina o **Source** e a **Nota MIDI** que o REAPER deve tocar.
3. Para o som vir da direção do objeto, marque **Enviar posição** e arraste o **Centro do ouvinte** (ex.: a câmera ou o centro da sala).
4. Em **Rede**, confira o IP/porta do Mac onde a ponte está rodando.
5. Chame os métodos a partir dos seus scripts (ver abaixo) ou teste pelos botões do Inspector no Play Mode.

![Ambisonic Note no cenário](Image.png)

O radar do Inspector mostra, visto de cima, de onde o ouvinte vai escutar o som (azimute e elevação enviados ao IEM).

## Métodos públicos

```csharp
using ImmersiveAudio.Osc;

[SerializeField] AmbisonicNote nota;

nota.SendNoteWithPosition();   // ex.: ao colidir
```

| Método | O que faz |
|---|---|
| `SendNote()` | Toque curto. A ponte desliga a nota sozinha (Duração ou 0,06 s). |
| `SendNoteWithPosition()` | Envia a posição e logo depois o toque curto. |
| `SendNoteOn()` | Começa uma nota **sustentada** (velocity padrão 110). |
| `SendNoteOff()` | Solta a nota sustentada (no REAPER, equivale a tirar o dedo da tecla). |
| `ToggleNote()` | Liga se estiver parada, desliga se estiver tocando. |
| `SendPosition()` | Envia a posição uma vez, sem tocar nada. |
| `StartSendingPosition()` / `StopSendingPosition()` | Liga/desliga o envio contínuo de posição. |
| `StopAll()` | Solta todas as notas e para a posição. Chamado sozinho ao desativar o objeto. |

Os métodos não têm parâmetros, então também podem ser ligados a **UnityEvents** (ex.: `OnClick` de um botão).

Propriedades para mudar em runtime: `Source`, `Note`, `Velocity`, `Duration`, `IsWithPosition`, `ListenerCenter`. Leitura: `IsHeld` (está tocando?).

## Variáveis do Inspector

| Variável | Tipo | Descrição |
|---|---|---|
| Source (ID da fonte) | `int` | Número que identifica a fonte sonora na ponte: **1..21** ou **30..120** (22..29 reservados). **Não é o canal MIDI**: a ponte calcula o canal a partir dele (ver mapa abaixo) e usa a porta do IEM 9000 + source. |
| Nota MIDI | `int` | 0..127. Qual som/sample o REAPER toca. |
| Velocity | `int` | 1..127. Vazio (0) = **110**. |
| Duração | `float` | Opcional, 0,01..10 s, só para toque curto. 0 = 0,06 s. |
| Enviar posição | `bool` | Liga o envio de `/ambi/position`. |
| Emissor do som | `Transform` | De onde o som sai. Vazio = o próprio objeto. |
| Centro do ouvinte | `GameObject` | Quem escuta. A posição é enviada relativa a ele. |
| Usar rotação do ouvinte | `bool` | Usa o "frente" do ouvinte como frente do som. |
| Acompanhar enquanto toca | `bool` | Atualiza a posição enquanto a nota soa. |
| Envios por segundo | `float` | 1..60. Só envia quando o objeto se move. |
| IP da ponte / Porta UDP | `string` / `int` | Mac com a ponte rodando (padrão `192.168.0.219:8000`). |
| Log no Console | `bool` | Mostra cada mensagem enviada. |

## Mapa de canais da ponte

| Source | MIDI no REAPER |
|---|---|
| 1..18 | canal 1 |
| 19 / 20 / 21 | canais 2 / 3 / 4 |
| 30..39, 40..49 … 110..119, 120 | canais 2, 3 … 10, 11 |

## Cuidados

- Sources no **mesmo canal MIDI** devem usar **notas diferentes**, senão o NoteOff de um corta o do outro.
- A ponte usa só a **direção** do som; a distância não muda o volume.
- Para a Duração e o NoteOff funcionarem, o instrumento no REAPER precisa obedecer note-offs (ReaSamplOmatic: *Obey note-offs*).

## Sobre os limites de source e canal

As faixas de source (1..21 e 30..120) e o mapa de canais acima **não são regras do componente, do MIDI ou do REAPER**: eles seguem o script Python `osc_bridge_ambisonics_ids_ate_120.py` usado neste projeto em específico. Cada projeto pode alterar essas regras no script da ponte conforme a sua necessidade, nos seguintes pontos:

- `midi_channel_for_source()`: qual canal MIDI cada source usa;
- `clients`: quais sources têm porta do IEM (`9000 + source`);
- `MAX_SOURCES`: o maior source aceito.

Se mudar a ponte, ajuste também `IsValidSource()` em `AmbisonicNote.cs` e o mapa de canais do editor (`MidiChannel()` e `SharedChannelGroup()` em `AmbisonicNoteEditor.cs`), para o Inspector continuar mostrando as informações corretas.

## Créditos

| Parte | Autoria |
|---|---|
| API Python (ponte OSC → MIDI/IEM) | Professor Alexandre Virginelli Maiorino |
| Projeto Unity | Stefane de Assis Orichuela |

**Instituições responsáveis:** AKCIT e UFRN (Universidade Federal do Rio Grande do Norte).
