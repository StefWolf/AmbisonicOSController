#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace ImmersiveAudio.Osc
{
    /// <summary>
    /// Inspector visual e didático do <see cref="AmbisonicNote"/>:
    ///   • cabeçalho com o status (edição / pronto / tocando / enviou);
    ///   • NOTA: para onde o source vai (canal MIDI, porta do IEM), teclado mostrando a nota, velocity e duração;
    ///   • POSIÇÃO: radar visto de cima com a direção que o IEM vai receber (azimute/elevação);
    ///   • REDE: IP/porta da ponte;
    ///   • TESTAR: botões para disparar cada método no Play Mode;
    ///   • CÓDIGO: exemplo pronto para copiar.
    /// Protegido por #if UNITY_EDITOR: funciona em qualquer pasta, mas o ideal é ficar numa pasta "Editor".
    /// </summary>
    [CustomEditor(typeof(AmbisonicNote)), CanEditMultipleObjects]
    public class AmbisonicNoteEditor : Editor
    {
        // ------------------------------------------------------------------
        // Propriedades serializadas
        // ------------------------------------------------------------------

        SerializedProperty pSource, pNote, pVelocity, pDuration;
        SerializedProperty pIsWithPosition, pPosition, pListener, pUseRotation, pFollow, pRate;
        SerializedProperty pIp, pPort, pLog;

        // ------------------------------------------------------------------
        // Visual
        // ------------------------------------------------------------------

        static readonly Color Accent = new Color(0.25f, 0.8f, 1f);
        static readonly Color NoteColor = new Color(0.68f, 0.48f, 1f);
        static readonly Color PositionColor = new Color(0.25f, 0.8f, 1f);
        static readonly Color NetworkColor = new Color(0.6f, 0.6f, 0.6f);
        static readonly Color TestColor = new Color(0.35f, 0.85f, 0.45f);
        static readonly Color CodeColor = new Color(1f, 0.65f, 0.25f);
        static readonly Color ErrorColor = new Color(0.9f, 0.3f, 0.3f);

        static readonly string[] NoteNames = { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };
        static readonly string[] Solfege = { "Dó", "Dó#", "Ré", "Ré#", "Mi", "Fá", "Fá#", "Sol", "Sol#", "Lá", "Lá#", "Si" };

        GUIStyle titleStyle, subtitleStyle, sectionTitleStyle, infoStyle, badgeStyle, sectionBoxStyle,
                 codeStyle, radarLabelStyle, keyLabelStyle, valueStyle;

        const string FoldNetworkKey = "AmbisonicNoteEditor.network";
        const string FoldCodeKey = "AmbisonicNoteEditor.code";

        // Última mensagem enviada (para o "ENVIOU" piscar no cabeçalho).
        double lastSendTime = -10;
        string lastMessage;

        // ==================================================================
        // Ciclo de vida
        // ==================================================================

        void OnEnable()
        {
            pSource = serializedObject.FindProperty("m_source");
            pNote = serializedObject.FindProperty("m_note");
            pVelocity = serializedObject.FindProperty("m_velocity");
            pDuration = serializedObject.FindProperty("m_duration");
            pIsWithPosition = serializedObject.FindProperty("m_isWithPosition");
            pPosition = serializedObject.FindProperty("m_position");
            pListener = serializedObject.FindProperty("m_listenerCenter");
            pUseRotation = serializedObject.FindProperty("m_useListenerRotation");
            pFollow = serializedObject.FindProperty("m_followWhilePlaying");
            pRate = serializedObject.FindProperty("m_positionsPerSecond");
            pIp = serializedObject.FindProperty("m_bridgeIp");
            pPort = serializedObject.FindProperty("m_bridgePort");
            pLog = serializedObject.FindProperty("m_logMessages");

            foreach (Object t in targets)
                if (t is AmbisonicNote n) n.MessageSent += OnMessageSent;
        }

        void OnDisable()
        {
            foreach (Object t in targets)
                if (t is AmbisonicNote n) n.MessageSent -= OnMessageSent;
        }

        void OnMessageSent(string address, object[] args)
        {
            lastSendTime = EditorApplication.timeSinceStartup;
            lastMessage = $"{address} {string.Join(" ", args)}";
            Repaint();
        }

        // Atualiza status em Play Mode e o radar enquanto os objetos se movem na cena.
        public override bool RequiresConstantRepaint() =>
            Application.isPlaying || (!serializedObject.isEditingMultipleObjects && pIsWithPosition.boolValue);

        // ==================================================================
        // Inspector
        // ==================================================================

        public override void OnInspectorGUI()
        {
            InitStyles();
            serializedObject.Update();

            DrawBanner();
            DrawNoteSection();
            DrawPositionSection();
            DrawNetworkSection();

            serializedObject.ApplyModifiedProperties();

            DrawTestSection();
            DrawCodeSection();
        }

        // ------------------------------------------------------------------
        // Cabeçalho
        // ------------------------------------------------------------------

        void DrawBanner()
        {
            Rect r = GUILayoutUtility.GetRect(0, 56, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint)
            {
                EditorGUI.DrawRect(r, EditorGUIUtility.isProSkin ? new Color(0.16f, 0.16f, 0.18f) : new Color(0.8f, 0.82f, 0.85f));
                EditorGUI.DrawRect(new Rect(r.x, r.yMax - 2, r.width, 2), Accent);
            }

            Texture icon = EditorGUIUtility.IconContent("AudioSource Icon").image;
            if (icon != null) GUI.DrawTexture(new Rect(r.x + 10, r.y + 12, 30, 30), icon, ScaleMode.ScaleToFit);

            const float badgeWidth = 96;
            GUI.Label(new Rect(r.x + 48, r.y + 9, r.width - badgeWidth - 60, 22), "Ambisonic Note", titleStyle);
            GUI.Label(new Rect(r.x + 48, r.y + 30, r.width - badgeWidth - 60, 18),
                      "Unity → ponte Python → REAPER (MIDI + IEM)", subtitleStyle);

            GetStatus(out string text, out Color color);
            Rect badge = new Rect(r.xMax - badgeWidth - 10, r.y + 17, badgeWidth, 22);
            if (Event.current.type == EventType.Repaint) EditorGUI.DrawRect(badge, color);
            GUI.Label(badge, text, badgeStyle);

            EditorGUILayout.Space(4);
        }

        void GetStatus(out string text, out Color color)
        {
            if (serializedObject.isEditingMultipleObjects) { text = "VÁRIOS"; color = NetworkColor; return; }

            var note = (AmbisonicNote)target;
            if (!AmbisonicNote.IsValidSource(pSource.intValue)) { text = "SOURCE INVÁLIDO"; color = ErrorColor; return; }
            if (!Application.isPlaying) { text = "EDIÇÃO"; color = NetworkColor; return; }
            if (EditorApplication.timeSinceStartup - lastSendTime < 0.25) { text = "ENVIOU"; color = CodeColor; return; }
            if (note.IsHeld) { text = "TOCANDO"; color = TestColor; return; }
            text = "PRONTO"; color = new Color(0.3f, 0.55f, 0.9f);
        }

        // ------------------------------------------------------------------
        // Nota
        // ------------------------------------------------------------------

        void DrawNoteSection()
        {
            BeginSection("NOTA", "Qual fonte toca e qual nota o REAPER recebe.", NoteColor);

            // Source
            EditorGUILayout.PropertyField(pSource, new GUIContent("Source (ID da fonte)",
                "Número que identifica esta fonte sonora na ponte: 1..21 ou 30..120. NÃO é o canal MIDI: " +
                "a ponte calcula o canal a partir dele e usa o IEM StereoEncoder da porta 9000 + source."));

            if (!pSource.hasMultipleDifferentValues)
            {
                int s = pSource.intValue;
                if (AmbisonicNote.IsValidSource(s))
                {
                    Info($"→ REAPER: MIDI canal {MidiChannel(s)}   ·   posição: IEM na porta UDP {9000 + s}");
                    string group = SharedChannelGroup(s);
                    if (group != null)
                        Info($"Os sources {group} dividem o MIDI canal {MidiChannel(s)}: use notas diferentes para cada fonte, " +
                             "senão o NoteOff de uma corta a outra.");
                }
                else
                {
                    EditorGUILayout.HelpBox(s >= 22 && s <= 29
                        ? $"Source {s} está reservado na ponte (22..29). Use 1..21 ou 30..120."
                        : $"Source {s} fora da faixa. Use 1..21 ou 30..120.", MessageType.Error);
                }
            }

            EditorGUILayout.Space(4);

            // Nota + teclado
            EditorGUILayout.IntSlider(pNote, 0, 127, new GUIContent("Nota MIDI", "0..127. No REAPER escolhe qual som/sample toca."));
            if (!pNote.hasMultipleDifferentValues) DrawKeyboard(pNote.intValue);

            EditorGUILayout.Space(4);

            // Velocity: 0 = "vazio" → padrão 110
            EditorGUI.showMixedValue = pVelocity.hasMultipleDifferentValues;
            bool useDefault = pVelocity.intValue == 0;
            bool newUseDefault = EditorGUILayout.Toggle(new GUIContent($"Velocity padrão ({AmbisonicNote.DefaultVelocity})",
                "Ligado: envia 110. Desligado: escolha a intensidade de 1 a 127."), useDefault);
            EditorGUI.showMixedValue = false;
            if (newUseDefault != useDefault) pVelocity.intValue = newUseDefault ? 0 : AmbisonicNote.DefaultVelocity;

            if (!newUseDefault)
            {
                EditorGUILayout.IntSlider(pVelocity, 1, 127, new GUIContent("Velocity", "Intensidade do toque (1..127)."));
                if (!pVelocity.hasMultipleDifferentValues) Info(VelocityDescription(pVelocity.intValue));
            }

            EditorGUILayout.Space(4);

            // Duração: 0 = padrão da ponte
            EditorGUI.showMixedValue = pDuration.hasMultipleDifferentValues;
            bool custom = pDuration.floatValue > 0f;
            bool newCustom = EditorGUILayout.Toggle(new GUIContent("Duração personalizada",
                "Desligado: a ponte usa 0,06 s. Ligado: escolha de 0,01 a 10 s."), custom);
            EditorGUI.showMixedValue = false;
            if (newCustom != custom) pDuration.floatValue = newCustom ? 0.5f : 0f;

            if (newCustom)
            {
                EditorGUILayout.Slider(pDuration, 0.01f, 10f, new GUIContent("Duração (s)"));
                Info("Vale para SendNote / SendNoteWithPosition. No REAPER o instrumento precisa obedecer note-offs " +
                     "(ReaSamplOmatic: \"Obey note-offs\" ligado), senão o som toca até o fim.");
            }
            else
            {
                Info("Toque curto: a ponte desliga a nota sozinha depois de 0,06 s.");
            }

            EndSection();
        }

        void DrawKeyboard(int note)
        {
            Rect r = GUILayoutUtility.GetRect(0, 34, GUILayout.ExpandWidth(true));
            float labelWidth = EditorGUIUtility.labelWidth;
            int pc = note % 12;
            int octave = note / 12 - 1;   // padrão: 60 = C4 (Dó central)

            GUI.Label(new Rect(r.x, r.y, labelWidth, r.height),
                      $"{NoteNames[pc]}{octave}  ·  {Solfege[pc]}{(note == 60 ? " central" : "")}", keyLabelStyle);

            if (Event.current.type != EventType.Repaint) return;

            float available = r.width - labelWidth - 4;
            float w = Mathf.Clamp(available / 7f, 10f, 26f);
            float x0 = r.x + labelWidth + 2;

            int[] whitePcs = { 0, 2, 4, 5, 7, 9, 11 };
            for (int i = 0; i < 7; i++)
            {
                var key = new Rect(x0 + i * w, r.y, w - 1, r.height);
                EditorGUI.DrawRect(key, whitePcs[i] == pc ? NoteColor : new Color(0.93f, 0.93f, 0.93f));
            }

            int[] blackPcs = { 1, 3, 6, 8, 10 };
            int[] afterWhite = { 0, 1, 3, 4, 5 };
            for (int k = 0; k < 5; k++)
            {
                var key = new Rect(x0 + (afterWhite[k] + 1) * w - w * 0.32f, r.y, w * 0.62f, r.height * 0.6f);
                EditorGUI.DrawRect(key, blackPcs[k] == pc ? NoteColor : new Color(0.12f, 0.12f, 0.12f));
            }
        }

        // ------------------------------------------------------------------
        // Posição
        // ------------------------------------------------------------------

        void DrawPositionSection()
        {
            BeginSection("POSIÇÃO", "De onde o som vem, em relação a quem escuta.", PositionColor);

            EditorGUI.showMixedValue = pIsWithPosition.hasMultipleDifferentValues;
            bool on = EditorGUILayout.ToggleLeft(new GUIContent("Enviar posição  (/ambi/position)",
                "Liga o posicionamento: o IEM StereoEncoder deste source passa a apontar para este objeto."),
                pIsWithPosition.boolValue, EditorStyles.boldLabel);
            EditorGUI.showMixedValue = false;
            if (on != pIsWithPosition.boolValue) pIsWithPosition.boolValue = on;

            if (!on && !pIsWithPosition.hasMultipleDifferentValues)
                Info("Desligado: o som toca, mas o IEM fica na última direção recebida.");

            using (new EditorGUI.DisabledScope(!on))
            {
                EditorGUILayout.PropertyField(pPosition, new GUIContent("Emissor do som", "Vazio = este próprio objeto."));
                if (on && !pPosition.hasMultipleDifferentValues && pPosition.objectReferenceValue == null)
                    Info("Vazio: usa a posição deste objeto.");

                EditorGUILayout.PropertyField(pListener, new GUIContent("Centro do ouvinte",
                    "Quem ESCUTA: o centro da sala / das caixas. A posição enviada é relativa a ele."));
                if (on && !pListener.hasMultipleDifferentValues && pListener.objectReferenceValue == null)
                    EditorGUILayout.HelpBox("Sem centro do ouvinte: a posição vai relativa à origem do mundo (0, 0, 0).",
                                            MessageType.Warning);

                EditorGUILayout.PropertyField(pUseRotation, new GUIContent("Usar rotação do ouvinte",
                    "Ligado: o \"frente\" do centro do ouvinte é o frente do som. Desligue se o centro for a cabeça " +
                    "do jogador e o som sair em caixas fixas na sala."));

                EditorGUILayout.PropertyField(pFollow, new GUIContent("Acompanhar enquanto toca",
                    "Enquanto a nota soa, continua mandando a posição para o som seguir o objeto em movimento."));

                if (pFollow.boolValue || pFollow.hasMultipleDifferentValues)
                {
                    EditorGUILayout.Slider(pRate, 1f, 60f, new GUIContent("Envios por segundo",
                        "Só envia quando o objeto se move (e a cada 0,5 s para manter sincronizado)."));
                }

                if (on && !serializedObject.isEditingMultipleObjects)
                {
                    EditorGUILayout.Space(6);
                    DrawRadar((AmbisonicNote)target);
                }
            }

            EndSection();
        }

        void DrawRadar(AmbisonicNote note)
        {
            Vector3 p = note.GetRelativePosition();
            float horizontal = new Vector2(p.x, p.z).magnitude;
            bool atCenter = horizontal < 1e-4f && Mathf.Abs(p.y) < 1e-4f;

            // Mesma conta da ponte: azimute positivo = esquerda (padrão IEM).
            float az = -Mathf.Atan2(p.x, p.z) * Mathf.Rad2Deg;
            float el = Mathf.Atan2(p.y, horizontal) * Mathf.Rad2Deg;

            EditorGUILayout.BeginHorizontal();

            const float size = 132;
            Rect r = GUILayoutUtility.GetRect(size, size, GUILayout.Width(size), GUILayout.Height(size));
            if (Event.current.type == EventType.Repaint) PaintRadar(r, p, el, atCenter);

            GUILayout.Space(10);
            EditorGUILayout.BeginVertical();
            GUILayout.Label("Visto de cima", EditorStyles.boldLabel);
            GUILayout.Label($"X {p.x:0.00}   Y {p.y:0.00}   Z {p.z:0.00}", valueStyle);
            EditorGUILayout.Space(4);
            if (atCenter)
            {
                GUILayout.Label("Som no centro do ouvinte:\na ponte ignora (sem direção).", infoStyle);
            }
            else
            {
                GUILayout.Label($"Azimute: {az:+0;-0;0}°  {AzimuthDescription(az)}", valueStyle);
                GUILayout.Label($"Elevação: {el:+0;-0;0}°  {ElevationDescription(el)}", valueStyle);
                GUILayout.Label($"Distância: {p.magnitude:0.00} m", valueStyle);
                EditorGUILayout.Space(2);
                GUILayout.Label("A ponte usa só a DIREÇÃO;\na distância não muda o volume.", infoStyle);
            }
            EditorGUILayout.EndVertical();

            EditorGUILayout.EndHorizontal();
        }

        void PaintRadar(Rect r, Vector3 p, float elevation, bool atCenter)
        {
            Vector2 c = r.center;
            float radius = r.width * 0.5f - 14f;

            EditorGUI.DrawRect(r, EditorGUIUtility.isProSkin ? new Color(0.13f, 0.13f, 0.15f) : new Color(0.75f, 0.77f, 0.8f));

            Color grid = EditorGUIUtility.isProSkin ? new Color(1f, 1f, 1f, 0.18f) : new Color(0f, 0f, 0f, 0.25f);
            Handles.color = grid;
            Handles.DrawWireDisc(c, Vector3.forward, radius);
            Handles.DrawWireDisc(c, Vector3.forward, radius * 0.5f);
            Handles.DrawLine(new Vector2(c.x, c.y - radius), new Vector2(c.x, c.y + radius));
            Handles.DrawLine(new Vector2(c.x - radius, c.y), new Vector2(c.x + radius, c.y));

            GUI.Label(new Rect(c.x - 30, r.y, 60, 14), "Frente", radarLabelStyle);
            GUI.Label(new Rect(c.x - 30, r.yMax - 14, 60, 14), "Trás", radarLabelStyle);
            GUI.Label(new Rect(r.x, c.y - 7, 14, 14), "E", radarLabelStyle);
            GUI.Label(new Rect(r.xMax - 14, c.y - 7, 14, 14), "D", radarLabelStyle);

            // Ouvinte
            Handles.color = EditorGUIUtility.isProSkin ? Color.white : Color.black;
            Handles.DrawSolidDisc(c, Vector3.forward, 4f);

            if (atCenter) return;

            // Fonte: direção no círculo; quanto mais alta/baixa, mais perto do centro (projeção da esfera).
            Vector2 dir = new Vector2(p.x, -p.z);   // tela: Y cresce para baixo, frente = cima
            if (dir.sqrMagnitude > 1e-8f) dir.Normalize();
            Vector2 point = c + dir * radius * Mathf.Cos(elevation * Mathf.Deg2Rad);

            Handles.color = new Color(Accent.r, Accent.g, Accent.b, 0.7f);
            Handles.DrawLine(c, point);
            Handles.color = elevation > 10f ? new Color(1f, 0.85f, 0.3f)
                          : elevation < -10f ? new Color(1f, 0.5f, 0.3f)
                          : Accent;
            Handles.DrawSolidDisc(point, Vector3.forward, 6f);
        }

        // ------------------------------------------------------------------
        // Rede
        // ------------------------------------------------------------------

        void DrawNetworkSection()
        {
            BeginSection(null, null, NetworkColor);

            bool fold = SessionState.GetBool(FoldNetworkKey, false);
            string summary = pIp.hasMultipleDifferentValues ? "vários" : $"{pIp.stringValue}:{pPort.intValue}";
            fold = EditorGUILayout.Foldout(fold, $"REDE   ·   ponte em {summary}", true, sectionTitleFoldout);
            SessionState.SetBool(FoldNetworkKey, fold);

            if (fold)
            {
                EditorGUILayout.PropertyField(pIp, new GUIContent("IP da ponte", "IP do Mac onde roda osc_bridge_ambisonics_ids_ate_120.py."));
                EditorGUILayout.PropertyField(pPort, new GUIContent("Porta UDP", "Porta em que a ponte escuta (padrão 8000)."));
                EditorGUILayout.PropertyField(pLog, new GUIContent("Log no Console", "Mostra cada mensagem enviada."));
                Info("Precisa ser o IP do Mac com a ponte rodando, na mesma rede do PC/headset.");
            }

            EndSection();
        }

        GUIStyle sectionTitleFoldout;

        // ------------------------------------------------------------------
        // Testar
        // ------------------------------------------------------------------

        void DrawTestSection()
        {
            BeginSection("TESTAR", "Dispara os métodos públicos, como outro script faria.", TestColor);

            if (!Application.isPlaying)
                EditorGUILayout.HelpBox("Entre no Play Mode para testar (com a ponte rodando no Mac).", MessageType.Info);

            using (new EditorGUI.DisabledScope(!Application.isPlaying))
            {
                EditorGUILayout.BeginHorizontal();
                if (ColoredButton("SendNote()", "Toque curto.", NoteColor)) ForEach(n => n.SendNote());
                if (ColoredButton("SendNoteWithPosition()", "Posição + toque curto.", PositionColor)) ForEach(n => n.SendNoteWithPosition());
                EditorGUILayout.EndHorizontal();

                EditorGUILayout.BeginHorizontal();
                if (ColoredButton("SendNoteOn()", "Começa a nota sustentada.", TestColor)) ForEach(n => n.SendNoteOn());
                if (ColoredButton("SendNoteOff()", "Solta a nota sustentada.", ErrorColor)) ForEach(n => n.SendNoteOff());
                EditorGUILayout.EndHorizontal();

                EditorGUILayout.BeginHorizontal();
                if (ColoredButton("SendPosition()", "Envia a posição uma vez.", PositionColor)) ForEach(n => n.SendPosition());
                if (ColoredButton("StopAll()", "Solta tudo e para a posição.", NetworkColor)) ForEach(n => n.StopAll());
                EditorGUILayout.EndHorizontal();
            }

            if (!string.IsNullOrEmpty(lastMessage))
                Info($"Última mensagem: {lastMessage}");

            EndSection();
        }

        void ForEach(System.Action<AmbisonicNote> action)
        {
            foreach (Object t in targets)
                if (t is AmbisonicNote n) action(n);
        }

        static bool ColoredButton(string text, string tooltip, Color color)
        {
            Color old = GUI.backgroundColor;
            GUI.backgroundColor = color;
            bool clicked = GUILayout.Button(new GUIContent(text, tooltip), GUILayout.Height(24));
            GUI.backgroundColor = old;
            return clicked;
        }

        // ------------------------------------------------------------------
        // Código
        // ------------------------------------------------------------------

        const string CodeExample =
            "// No seu script (arraste o objeto no Inspector ou use GetComponent):\n" +
            "[SerializeField] AmbisonicNote nota;\n" +
            "\n" +
            "nota.SendNote();              // toque curto\n" +
            "nota.SendNoteWithPosition();  // toque curto vindo deste ponto\n" +
            "nota.SendNoteOn();            // começa a tocar...\n" +
            "nota.SendNoteOff();           // ...e para\n" +
            "\n" +
            "nota.Note = 64;               // trocar a nota por código\n" +
            "if (nota.IsHeld) { }          // está tocando?";

        void DrawCodeSection()
        {
            BeginSection(null, null, CodeColor);

            bool fold = SessionState.GetBool(FoldCodeKey, false);
            fold = EditorGUILayout.Foldout(fold, "CÓDIGO   ·   como chamar de outro script", true, sectionTitleFoldout);
            SessionState.SetBool(FoldCodeKey, fold);

            if (fold)
            {
                Info("Precisa de: using ImmersiveAudio.Osc;   Os métodos também aparecem em UnityEvents (ex.: OnClick de botão).");
                GUILayout.Label(CodeExample, codeStyle);
                if (GUILayout.Button("Copiar código"))
                {
                    EditorGUIUtility.systemCopyBuffer = "using ImmersiveAudio.Osc;\n\n" + CodeExample;
                    Debug.Log("[AmbisonicNote] Exemplo copiado para a área de transferência.");
                }
            }

            EndSection();
        }

        // ==================================================================
        // Helpers de layout
        // ==================================================================

        void BeginSection(string title, string subtitle, Color color)
        {
            EditorGUILayout.Space(6);
            Rect r = EditorGUILayout.BeginVertical(sectionBoxStyle);
            if (Event.current.type == EventType.Repaint)
                EditorGUI.DrawRect(new Rect(r.x, r.y, 3, r.height), color);

            if (title != null)
            {
                Color old = GUI.contentColor;
                GUI.contentColor = color;
                GUILayout.Label(title, sectionTitleStyle);
                GUI.contentColor = old;
            }
            if (subtitle != null) GUILayout.Label(subtitle, infoStyle);
            if (title != null || subtitle != null) EditorGUILayout.Space(3);
        }

        static void EndSection()
        {
            EditorGUILayout.Space(2);
            EditorGUILayout.EndVertical();
        }

        void Info(string text) => GUILayout.Label(text, infoStyle);

        void InitStyles()
        {
            if (titleStyle != null) return;

            titleStyle = new GUIStyle(EditorStyles.boldLabel) { fontSize = 15 };
            subtitleStyle = new GUIStyle(EditorStyles.miniLabel);
            sectionTitleStyle = new GUIStyle(EditorStyles.boldLabel) { fontSize = 12 };
            sectionTitleFoldout = new GUIStyle(EditorStyles.foldout) { fontStyle = FontStyle.Bold };
            infoStyle = new GUIStyle(EditorStyles.miniLabel) { wordWrap = true };
            infoStyle.normal.textColor = EditorGUIUtility.isProSkin ? new Color(0.65f, 0.65f, 0.65f) : new Color(0.35f, 0.35f, 0.35f);
            valueStyle = new GUIStyle(EditorStyles.label);
            badgeStyle = new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleCenter, fontSize = 10 };
            badgeStyle.normal.textColor = Color.white;
            radarLabelStyle = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter, fontSize = 9 };
            keyLabelStyle = new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleLeft, fontStyle = FontStyle.Bold };
            sectionBoxStyle = new GUIStyle(EditorStyles.helpBox) { padding = new RectOffset(12, 8, 6, 6) };
            codeStyle = new GUIStyle(EditorStyles.textArea) { wordWrap = false, fontSize = 11, padding = new RectOffset(8, 8, 6, 6) };
        }

        // ==================================================================
        // Textos didáticos (mesmo mapa da ponte Python)
        // ==================================================================

        static int MidiChannel(int s) =>
            s <= 18 ? 1 : s == 19 ? 2 : s == 20 ? 3 : s == 21 ? 4 : 2 + (s - 30) / 10;

        static string SharedChannelGroup(int s)
        {
            if (s >= 1 && s <= 18) return "1..18";
            if (s >= 30 && s <= 119)
            {
                int lo = 30 + (s - 30) / 10 * 10;
                return $"{lo}..{lo + 9}";
            }
            return null;   // 19, 20, 21 e 120 têm canal próprio
        }

        static string VelocityDescription(int v) =>
            v < 40 ? "Suave (pianíssimo)" : v < 80 ? "Médio" : v < 110 ? "Forte" : "Muito forte";

        static string AzimuthDescription(float az)
        {
            float a = Mathf.Abs(az);
            if (a < 10f) return "(à frente)";
            if (a > 170f) return "(atrás)";
            return az > 0f ? "(à esquerda)" : "(à direita)";
        }

        static string ElevationDescription(float el) =>
            el > 10f ? "(acima)" : el < -10f ? "(abaixo)" : "(na altura do ouvido)";
    }
}
#endif
