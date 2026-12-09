using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// Dispara um UnityEvent a cada X segundos.
/// Os métodos chamados são escolhidos no Inspector, na lista "Ao Disparar".
/// </summary>
public class Temporizador : MonoBehaviour
{
    [Tooltip("Intervalo em segundos entre cada disparo.")]
    [Min(0.01f)][SerializeField] private float intervalo = 1f;

    [Tooltip("Dispara uma vez logo ao ativar, sem esperar o primeiro intervalo.")]
    [SerializeField] private bool dispararAoIniciar = false;

    [Tooltip("Métodos chamados a cada disparo.")]
    [SerializeField] private UnityEvent aoDisparar;

    private float acumulado;

    private void OnEnable()
    {
        acumulado = 0f;
        if (dispararAoIniciar) aoDisparar.Invoke();
    }

    private void Update()
    {
        acumulado += Time.deltaTime;

        if (acumulado >= intervalo)
        {
            // Subtrai em vez de zerar: mantém o ritmo exato sem acumular atraso.
            acumulado -= intervalo;
            aoDisparar.Invoke();
        }
    }
}