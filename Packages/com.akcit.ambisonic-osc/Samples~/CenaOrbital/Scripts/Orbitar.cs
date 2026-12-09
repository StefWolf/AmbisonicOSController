using UnityEngine;

/// <summary>
/// Faz um GameObject orbitar um ponto central em raio R, com velocidade definida no Inspector.
/// A órbita é no plano horizontal (XZ) do mundo.
/// </summary>
public class Orbitar : MonoBehaviour
{
    [Header("Referências")]
    [Tooltip("Objeto que vai orbitar. Se ficar vazio, usa este próprio GameObject.")]
    [SerializeField] private Transform alvo;

    [Tooltip("Ponto central da órbita (pode se mover). Se ficar vazio, usa 'Centro Fixo'.")]
    [SerializeField] private Transform centro;

    [Tooltip("Centro usado quando nenhum Transform de centro é definido.")]
    [SerializeField] private Vector3 centroFixo = Vector3.zero;

    [Header("Órbita")]
    [Tooltip("Velocidade em graus por segundo. Valor negativo inverte o sentido.")]
    [SerializeField] private float velocidade = 45f;

    [Tooltip("Raio da órbita.")]
    [Min(0f)][SerializeField] private float raio = 5f;

    [Tooltip("Altura do objeto em relação ao centro.")]
    [SerializeField] private float altura = 0f;

    private const float DoisPi = Mathf.PI * 2f;
    private float angulo; // em radianos

    private void Awake()
    {
        if (alvo == null) alvo = transform;

        // Começa a órbita a partir da posição atual do objeto, sem "pulo" no primeiro frame.
        Vector3 offset = alvo.position - PegarCentro();
        angulo = Mathf.Atan2(offset.z, offset.x);
    }

    private void Update()
    {
        // Mantém o ângulo entre 0 e 2π para não perder precisão com o tempo.
        angulo = Mathf.Repeat(angulo + velocidade * Mathf.Deg2Rad * Time.deltaTime, DoisPi);

        Vector3 c = PegarCentro();
        alvo.position = new Vector3(
            c.x + Mathf.Cos(angulo) * raio,
            c.y + altura,
            c.z + Mathf.Sin(angulo) * raio);
    }

    private Vector3 PegarCentro() => centro != null ? centro.position : centroFixo;
}