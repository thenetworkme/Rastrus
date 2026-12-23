namespace Rastro;

/// <summary>Avisa cuando se llevan varios minutos en apps de distracción durante una sesión. Como Tracker, recibe la hora por parámetro.</summary>
public sealed class Distraction
{
    public const long Limit = 5 * 60_000;
    const long Forget = 60_000, Gap = 90_000;

    long session, spent, last, left;
    bool red;

    /// <summary>session: la que está en marcha, o 0 si no cuenta (pausa, ausencia o descanso). red: la app al frente es de distracción.
    /// Al salir de ella el aviso se quita al momento, pero la cuenta solo vuelve a cero tras un minuto fuera: asomarse a otra app no la borra.</summary>
    public bool See(long session, bool red, long now)
    {
        if (session == 0 || session != this.session || now < last)
        {
            (this.session, spent, last, left, this.red) = (session, 0, now, now, session != 0 && red);
            return false;
        }
        if (this.red)
        {
            if (now - last <= Gap) spent += now - last; // un hueco mayor es que el proceso estuvo congelado
            left = now;
        }
        else if (now - left >= Forget) spent = 0;
        (last, this.red) = (now, red);
        return red && spent >= Limit;
    }
}
