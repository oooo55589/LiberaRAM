using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace LiberaRam
{
    static class Tests
    {
        const long MB = 1024 * 1024;
        static int fallos;

        static void Comprobar(bool ok, string nombre)
        {
            Console.WriteLine((ok ? "OK    " : "FALLO ") + nombre);
            if (!ok) fallos++;
        }

        static List<long> Serie(int muestras, Func<int, long> valor)
        {
            return Enumerable.Range(0, muestras).Select(valor).ToList();
        }

        static int Main()
        {
            int n = LeakWatcher.Window;
            Comprobar(LeakWatcher.IsLeak(Serie(n, i => (500 + 20 * i) * MB)), "subida constante: posible fuga");
            Comprobar(!LeakWatcher.IsLeak(Serie(n - 1, i => (500 + 20 * i) * MB)), "menos de 10 minutos: sin aviso");
            Comprobar(!LeakWatcher.IsLeak(Serie(n, i => 500 * MB)), "memoria estable: sin aviso");
            Comprobar(!LeakWatcher.IsLeak(Serie(n, i => (i < 5 ? 500 : 1200) * MB)), "un solo salto: sin aviso");

            Comprobar(Memory.IsProtected("RobloxPlayerBeta") && Memory.IsProtected("VALORANT-Win64-Shipping"), "juegos con antitrampas protegidos");
            Comprobar(!Memory.IsProtected("notepad"), "programa normal sin proteger");

            var m = Memory.Read();
            Comprobar(m.Total > 0 && m.Available <= m.Total && m.UsedPercent >= 0 && m.UsedPercent <= 100, "lectura de la RAM");

            string ini = Path.GetTempFileName();
            try
            {
                new Settings { Auto = true, OnlyHigh = false, Minutes = 30 }.Save(ini);
                var s = Settings.Load(ini);
                Comprobar(s.Auto && !s.OnlyHigh && s.Minutes == 30, "los ajustes se guardan");
                File.WriteAllText(ini, "minutos=99999\nauto=quizas\nbasura");
                s = Settings.Load(ini);
                Comprobar(s.Minutes == 1440 && !s.Auto, "ajustes estropeados: valores validos");
            }
            finally { File.Delete(ini); }

            Console.WriteLine(fallos == 0 ? "Todo bien." : fallos + " fallos.");
            return fallos == 0 ? 0 : 1;
        }
    }
}
