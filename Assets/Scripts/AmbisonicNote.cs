using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace ImmersiveAudio.Osc
{
    /// <summary>
    /// Componente AUTOSSUFICIENTE de uma nota ambisonic. Coloque no objeto que é o foco do som
    /// e chame os métodos públicos a partir dos seus próprios scripts (colisão, gatilho, botão,
    /// UnityEvent, Timeline...). Não depende de nenhum outro script do projeto.
    ///
    /// Fala com a ponte Python (osc_bridge_ambisonics_ids_ate_120.py) por OSC/UDP:
    ///   /ambi/note     source nota velocity [duração]   → nota curta (a ponte desliga sozinha)
    ///   /ambi/noteon   source nota velocity             → nota sustentada (até o NoteOff)
    ///   /ambi/noteoff  source nota                      → solta a nota sustentada
    ///   /ambi/position source x y z                     → posição relativa ao centro do ouvinte
    ///
    /// Sources válidos na ponte: 1..21 e 30..120 (22..29 são reservados e rejeitados).
    ///   1..18 → MIDI canal 1 · 19/20/21 → canais 2/3/4 · 30..39 → 2, 40..49 → 3 ... 120 → 11
    ///   Posição: IEM StereoEncoder na porta UDP 9000 + source.
    ///
    /// Atenção: sources no MESMO canal MIDI que tocam a MESMA nota se atrapalham na ponte
    /// (o NoteOff de um corta o do outro). Dê notas diferentes para fontes do mesmo canal.
    /// </summary>
    [AddComponentMenu("Ambisonic/Ambisonic Note")]
    public class AmbisonicNote : MonoBehaviour
    {
        // ==================================================================
        // Constantes
        // ==================================================================

        /// <summary>Velocity usada quando m_velocity está em 0 ("vazio").</summary>
        public const int DefaultVelocity = 110;

        const string AddressNote = "/ambi/note";
        const string AddressNoteOn = "/ambi/noteon";
        const string AddressNoteOff = "/ambi/noteoff";
        const string AddressPosition = "/ambi/position";

        // A ponte processa cada pacote numa thread própria: um NoteOff colado no NoteOn pode ser
        // executado ANTES dele e deixar a nota presa. Garantimos este intervalo mínimo entre os dois.
        const float MinSecondsBetweenOnAndOff = 0.03f;

        // Mesmo parado, reenvia a posição de tempos em tempos (caso o REAPER/IEM tenha reiniciado).
        const float PositionKeepAliveSeconds = 0.5f;

        // ==================================================================
        // Inspector
        // ==================================================================

        [Header("Nota")]
        [Tooltip("ID desta fonte sonora na ponte: 1..21 ou 30..120 (não é o canal MIDI). A ponte calcula o canal MIDI e qual " +
                 "IEM StereoEncoder (porta 9000 + source) posiciona este som.")]
        [SerializeField] private int m_source = 1;

        [Tooltip("Nota MIDI (0..127). No REAPER, normalmente escolhe qual sample/som toca.")]
        [SerializeField, Range(0, 127)] private int m_note = 60;

        [Tooltip("Intensidade (1..127). 0 = vazio → usa o padrão 110.")]
        [SerializeField, Range(0, 127)] private int m_velocity = 0;

        [Tooltip("Opcional. Duração em segundos da nota curta (0,01..10). 0 = padrão da ponte (0,06 s). " +
                 "Só tem efeito se o instrumento no REAPER obedecer note-offs.")]
        [SerializeField, Min(0f)] private float m_duration = 0f;

        [Header("Posição")]
        [Tooltip("Liga o envio de posição (/ambi/position) para o som vir da direção deste objeto.")]
        [SerializeField] private bool m_isWithPosition = false;

        [Tooltip("De onde o som sai. Vazio = este próprio objeto.")]
        [SerializeField, AmbisonicEnableIf(nameof(m_isWithPosition))] private Transform m_position;

        [Tooltip("Centro do ouvinte: o ponto que ESCUTA o som (centro da sala/das caixas). " +
                 "A posição enviada é relativa a ele. Vazio = origem do mundo (0,0,0).")]
        [SerializeField, AmbisonicEnableIf(nameof(m_isWithPosition))] private GameObject m_listenerCenter;

        [Tooltip("Considera a rotação do centro do ouvinte (o \"frente\" dele vira o frente do som). " +
                 "Desligue se o centro for a cabeça do jogador e o som sai em caixas fixas na sala.")]
        [SerializeField, AmbisonicEnableIf(nameof(m_isWithPosition))] private bool m_useListenerRotation = true;

        [Tooltip("Enquanto a nota toca, continua mandando a posição (para o som acompanhar o objeto em movimento).")]
        [SerializeField, AmbisonicEnableIf(nameof(m_isWithPosition))] private bool m_followWhilePlaying = true;

        [Tooltip("Envios de posição por segundo enquanto acompanha (1..60). Só envia se o objeto se mover.")]
        [SerializeField, AmbisonicEnableIf(nameof(m_isWithPosition))] private float m_positionsPerSecond = 30f;

        [Header("Rede (ponte Python no Mac)")]
        [Tooltip("IP do Mac onde a ponte Python está rodando.")]
        [SerializeField] private string m_bridgeIp = "192.168.0.219";

        [Tooltip("Porta UDP em que a ponte escuta (padrão 8000).")]
        [SerializeField] private int m_bridgePort = 8000;

        [Tooltip("Mostra no Console cada mensagem enviada.")]
        [SerializeField] private bool m_logMessages = false;

        // ==================================================================
        // Propriedades públicas (para mudar a nota por código em runtime)
        // ==================================================================

        /// <summary>Source na ponte (1..21 ou 30..120).</summary>
        public int Source { get => m_source; set => m_source = value; }

        /// <summary>Nota MIDI (0..127).</summary>
        public int Note { get => m_note; set => m_note = Mathf.Clamp(value, 0, 127); }

        /// <summary>Velocity configurada (0 = usa <see cref="DefaultVelocity"/>).</summary>
        public int Velocity { get => m_velocity; set => m_velocity = Mathf.Clamp(value, 0, 127); }

        /// <summary>Duração da nota curta em segundos (0 = padrão da ponte).</summary>
        public float Duration { get => m_duration; set => m_duration = Mathf.Max(0f, value); }

        /// <summary>Liga/desliga o envio de posição.</summary>
        public bool IsWithPosition { get => m_isWithPosition; set => m_isWithPosition = value; }

        /// <summary>Centro do ouvinte (pode ser trocado em runtime, ex.: ao carregar a sala).</summary>
        public GameObject ListenerCenter { get => m_listenerCenter; set => m_listenerCenter = value; }

        /// <summary>true enquanto houver nota sustentada (SendNoteOn sem SendNoteOff).</summary>
        public bool IsHeld => m_heldNotes.Count > 0;

        /// <summary>Velocity que realmente vai na mensagem (resolve o "vazio" → 110).</summary>
        public int EffectiveVelocity => m_velocity < 1 ? DefaultVelocity : Mathf.Min(m_velocity, 127);

        /// <summary>true se o source está numa faixa que a ponte aceita.</summary>
        public bool HasValidSource => IsValidSource(m_source);

        /// <summary>Disparado depois de cada mensagem enviada (endereço e argumentos). Útil para HUD/log.</summary>
        public event Action<string, object[]> MessageSent;

        // ==================================================================
        // Estado interno
        // ==================================================================

        // Notas sustentadas tocando agora. Guarda source+nota do momento do NoteOn, para o NoteOff
        // soltar a nota certa mesmo se m_note/m_source forem trocados enquanto ela toca.
        readonly List<(int source, int note)> m_heldNotes = new List<(int, int)>();

        float m_lastNoteOnTime = float.NegativeInfinity;
        Coroutine m_pendingNoteOff;

        Coroutine m_positionRoutine;
        bool m_manualPositionStream;
        float m_streamUntil;
        Vector3 m_lastSentPosition = new Vector3(float.NaN, float.NaN, float.NaN);
        float m_lastPositionSendTime = float.NegativeInfinity;

        IPEndPoint m_endPoint;
        static UdpClient s_udp;

        // ==================================================================
        // Notas
        // ==================================================================

        /// <summary>
        /// Toca uma nota CURTA (a ponte desliga sozinha depois de m_duration ou 0,06 s).
        /// Não envia posição. Use para golpes, gatilhos e efeitos pontuais.
        /// </summary>
        public bool SendNote()
        {
            if (!CheckSource()) return false;

            return m_duration > 0f
                ? Send(AddressNote, m_source, m_note, EffectiveVelocity, Mathf.Clamp(m_duration, 0.01f, 10f))
                : Send(AddressNote, m_source, m_note, EffectiveVelocity);
        }

        /// <summary>
        /// Envia a posição e logo em seguida toca a nota curta. Se m_followWhilePlaying estiver
        /// ligado, continua mandando a posição durante a duração da nota.
        /// Se m_isWithPosition estiver desligado, avisa e toca só a nota.
        /// </summary>
        public bool SendNoteWithPosition()
        {
            if (!m_isWithPosition)
            {
                Debug.LogWarning($"[AmbisonicNote] '{name}': 'Is With Position' está desligado; tocando sem posição.", this);
                return SendNote();
            }

            SendPosition();
            bool ok = SendNote();

            if (ok && m_followWhilePlaying && m_duration > 0f)
            {
                m_streamUntil = Mathf.Max(m_streamUntil, Time.time + Mathf.Min(m_duration, 10f));
                EnsurePositionRoutine();
            }
            return ok;
        }

        /// <summary>
        /// Começa uma nota SUSTENTADA: ela toca até <see cref="SendNoteOff"/>. Velocity padrão 110.
        /// Se m_isWithPosition estiver ligado, envia a posição antes (e acompanha o objeto enquanto toca,
        /// se m_followWhilePlaying estiver ligado). Chamar de novo reinicia a nota.
        /// </summary>
        public bool SendNoteOn()
        {
            if (!CheckSource()) return false;

            // Um NoteOff atrasado pendente não pode cortar esta nota nova.
            CancelPendingNoteOff();

            if (m_isWithPosition) SendPosition();

            bool ok = Send(AddressNoteOn, m_source, m_note, EffectiveVelocity);
            if (!ok) return false;

            var key = (m_source, m_note);
            if (!m_heldNotes.Contains(key)) m_heldNotes.Add(key);
            m_lastNoteOnTime = Time.realtimeSinceStartup;

            if (m_isWithPosition && m_followWhilePlaying) EnsurePositionRoutine();
            return true;
        }

        /// <summary>
        /// Solta as notas sustentadas iniciadas por <see cref="SendNoteOn"/> (no REAPER, equivale a
        /// tirar o dedo da tecla: o instrumento entra no "release" e o som para).
        /// Se for chamado colado no NoteOn, espera alguns milissegundos para a ponte não inverter a ordem.
        /// </summary>
        public void SendNoteOff()
        {
            if (m_heldNotes.Count == 0) return;

            var notes = new List<(int source, int note)>(m_heldNotes);
            m_heldNotes.Clear();

            float wait = MinSecondsBetweenOnAndOff - (Time.realtimeSinceStartup - m_lastNoteOnTime);
            if (wait > 0f && isActiveAndEnabled)
            {
                CancelPendingNoteOff();
                m_pendingNoteOff = StartCoroutine(NoteOffAfter(wait, notes));
            }
            else
            {
                SendNoteOffNow(notes);
            }
        }

        /// <summary>Liga a nota se estiver desligada, desliga se estiver tocando. Prático para botões.</summary>
        public void ToggleNote()
        {
            if (IsHeld) SendNoteOff();
            else SendNoteOn();
        }

        /// <summary>Solta tudo e para de mandar posição. Chamado sozinho ao desativar/destruir o objeto.</summary>
        public void StopAll()
        {
            CancelPendingNoteOff();
            SendNoteOffNow(new List<(int, int)>(m_heldNotes));
            m_heldNotes.Clear();
            StopSendingPosition();
            m_streamUntil = 0f;
        }

        // ==================================================================
        // Posição
        // ==================================================================

        /// <summary>
        /// Envia UMA vez a posição deste som relativa ao centro do ouvinte. Só posiciona: não toca nada.
        /// Funciona mesmo com m_isWithPosition desligado (chamada explícita).
        /// </summary>
        public bool SendPosition()
        {
            if (!CheckSource()) return false;

            Vector3 p = GetRelativePosition();
            if (!IsFinite(p))
            {
                Debug.LogWarning($"[AmbisonicNote] '{name}': posição inválida (NaN/Infinito), não enviada.", this);
                return false;
            }

            bool ok = Send(AddressPosition, m_source, p.x, p.y, p.z);
            if (ok)
            {
                m_lastSentPosition = p;
                m_lastPositionSendTime = Time.time;
            }
            return ok;
        }

        /// <summary>Começa a mandar a posição continuamente (até <see cref="StopSendingPosition"/>), mesmo sem nota tocando.</summary>
        public void StartSendingPosition()
        {
            m_manualPositionStream = true;
            EnsurePositionRoutine();
        }

        /// <summary>Para o envio contínuo de posição.</summary>
        public void StopSendingPosition()
        {
            m_manualPositionStream = false;
            if (m_positionRoutine != null) StopCoroutine(m_positionRoutine);
            m_positionRoutine = null;
        }

        /// <summary>
        /// Posição que será enviada: de m_position (ou deste objeto) relativa ao centro do ouvinte,
        /// no padrão Unity (X direita, Y cima, Z frente). Pública para depuração/Gizmos.
        /// </summary>
        public Vector3 GetRelativePosition()
        {
            Vector3 world = (m_position != null ? m_position : transform).position;
            if (m_listenerCenter == null) return world;

            Transform center = m_listenerCenter.transform;
            Vector3 delta = world - center.position;
            return m_useListenerRotation ? Quaternion.Inverse(center.rotation) * delta : delta;
        }

        void EnsurePositionRoutine()
        {
            if (m_positionRoutine == null && isActiveAndEnabled)
                m_positionRoutine = StartCoroutine(PositionRoutine());
        }

        IEnumerator PositionRoutine()
        {
            while (m_manualPositionStream || IsHeld || Time.time < m_streamUntil)
            {
                Vector3 p = GetRelativePosition();
                bool moved = !((p - m_lastSentPosition).sqrMagnitude < 1e-6f);   // NaN inicial conta como "moveu"
                bool keepAlive = Time.time - m_lastPositionSendTime >= PositionKeepAliveSeconds;
                if (moved || keepAlive) SendPosition();

                yield return new WaitForSeconds(1f / Mathf.Clamp(m_positionsPerSecond, 1f, 60f));
            }
            m_positionRoutine = null;
        }

        // ==================================================================
        // Ciclo de vida Unity
        // ==================================================================

        void OnDisable()
        {
            // Objeto desativado/destruído: não deixa nota presa no REAPER.
            StopAll();
            m_positionRoutine = null;
            m_pendingNoteOff = null;
        }

        void OnValidate()
        {
            m_duration = Mathf.Clamp(m_duration, 0f, 10f);
            m_positionsPerSecond = Mathf.Clamp(m_positionsPerSecond, 1f, 60f);
            m_bridgePort = Mathf.Clamp(m_bridgePort, 1, 65535);
            m_endPoint = null;   // IP/porta podem ter mudado

            if (!IsValidSource(m_source))
                Debug.LogWarning($"[AmbisonicNote] '{name}': source {m_source} inválido. Use 1..21 ou 30..120 " +
                                 "(22..29 são reservados na ponte).", this);
        }

        void OnDrawGizmosSelected()
        {
            if (!m_isWithPosition) return;

            Vector3 from = m_listenerCenter != null ? m_listenerCenter.transform.position : Vector3.zero;
            Vector3 to = (m_position != null ? m_position : transform).position;
            Gizmos.color = new Color(0.25f, 0.8f, 1f);
            Gizmos.DrawLine(from, to);
            Gizmos.DrawWireSphere(to, 0.25f);
        }

        // ==================================================================
        // Envio OSC
        // ==================================================================

        /// <summary>Faixas aceitas pela ponte: 1..21 e 30..120.</summary>
        public static bool IsValidSource(int source) =>
            (source >= 1 && source <= 21) || (source >= 30 && source <= 120);

        bool CheckSource()
        {
            if (HasValidSource) return true;
            Debug.LogWarning($"[AmbisonicNote] '{name}': source {m_source} inválido (use 1..21 ou 30..120). Nada enviado.", this);
            return false;
        }

        IEnumerator NoteOffAfter(float seconds, List<(int source, int note)> notes)
        {
            yield return new WaitForSecondsRealtime(seconds);
            m_pendingNoteOff = null;
            SendNoteOffNow(notes);
        }

        void CancelPendingNoteOff()
        {
            if (m_pendingNoteOff != null) StopCoroutine(m_pendingNoteOff);
            m_pendingNoteOff = null;
        }

        void SendNoteOffNow(List<(int source, int note)> notes)
        {
            foreach (var (source, note) in notes)
                Send(AddressNoteOff, source, note);
        }

        /// <summary>
        /// Envia qualquer mensagem OSC para a ponte (int, float e string). Use para endereços próprios.
        /// </summary>
        public bool Send(string address, params object[] args)
        {
            try
            {
                if (m_endPoint == null) m_endPoint = ResolveEndPoint();

                s_udp ??= new UdpClient();
                byte[] packet = BuildOscMessage(address, args);
                s_udp.Send(packet, packet.Length, m_endPoint);

                if (m_logMessages)
                    Debug.Log($"[AmbisonicNote] {address} {string.Join(" ", args)} → {m_endPoint}", this);

                MessageSent?.Invoke(address, args);
                return true;
            }
            catch (Exception e)
            {
                m_endPoint = null;
                Debug.LogError($"[AmbisonicNote] '{name}': falha ao enviar {address}: {e.Message}", this);
                return false;
            }
        }

        IPEndPoint ResolveEndPoint()
        {
            if (!IPAddress.TryParse(m_bridgeIp, out IPAddress ip))
                ip = Dns.GetHostAddresses(m_bridgeIp)[0];
            return new IPEndPoint(ip, m_bridgePort);
        }

        static bool IsFinite(Vector3 v) =>
            !(float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z) ||
              float.IsInfinity(v.x) || float.IsInfinity(v.y) || float.IsInfinity(v.z));

        /// <summary>Monta um pacote OSC 1.0 (endereço, type tags, argumentos big-endian alinhados em 4 bytes).</summary>
        static byte[] BuildOscMessage(string address, object[] args)
        {
            var data = new List<byte>(64);
            AddPaddedString(data, address);

            var tags = new StringBuilder(",");
            foreach (object arg in args)
            {
                switch (arg)
                {
                    case int _: tags.Append('i'); break;
                    case float _: tags.Append('f'); break;
                    case string _: tags.Append('s'); break;
                    default: throw new ArgumentException($"Tipo OSC não suportado: {arg?.GetType().Name ?? "null"}");
                }
            }
            AddPaddedString(data, tags.ToString());

            foreach (object arg in args)
            {
                switch (arg)
                {
                    case int i: AddBigEndian(data, BitConverter.GetBytes(i)); break;
                    case float f: AddBigEndian(data, BitConverter.GetBytes(f)); break;
                    case string s: AddPaddedString(data, s); break;
                }
            }
            return data.ToArray();
        }

        static void AddPaddedString(List<byte> data, string value)
        {
            data.AddRange(Encoding.ASCII.GetBytes(value));
            data.Add(0);
            while (data.Count % 4 != 0) data.Add(0);
        }

        static void AddBigEndian(List<byte> data, byte[] bytes)
        {
            if (BitConverter.IsLittleEndian) Array.Reverse(bytes);
            data.AddRange(bytes);
        }
    }

    // ======================================================================
    // Atributo "habilitado se": deixa o campo cinza (desabilitado) no Inspector quando o bool for false.
    // Nome próprio para não colidir com EnableIf do Odin/NaughtyAttributes em outros projetos.
    // ======================================================================

    /// <summary>Desabilita o campo no Inspector enquanto o bool indicado for false.</summary>
    public class AmbisonicEnableIfAttribute : PropertyAttribute
    {
        public readonly string BoolField;
        public AmbisonicEnableIfAttribute(string boolField) => BoolField = boolField;
    }

#if UNITY_EDITOR
    [CustomPropertyDrawer(typeof(AmbisonicEnableIfAttribute))]
    class AmbisonicEnableIfDrawer : PropertyDrawer
    {
        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            var attr = (AmbisonicEnableIfAttribute)attribute;
            SerializedProperty condition = property.serializedObject.FindProperty(attr.BoolField);
            bool enabled = condition == null || condition.boolValue;

            using (new EditorGUI.DisabledScope(!enabled))
                EditorGUI.PropertyField(position, property, label, true);
        }

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label) =>
            EditorGUI.GetPropertyHeight(property, label, true);
    }
#endif
}
