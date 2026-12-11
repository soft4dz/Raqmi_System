namespace RaqmiSystem.Application.Pilotage;

/// <summary>
/// Regroupe des dates en plages de jours consecutifs : 29/11, 30/11, 01/12 et 05/12 donnent
/// [29/11 - 01/12] et [05/12 - 05/12]. Sert a ecrire une liste de journees manquantes sous
/// une forme lisible ; aucune regle metier ici, seulement l'ordre du calendrier.
/// </summary>
public static class DateRuns
{
    public static IReadOnlyList<(DateOnly First, DateOnly Last)> Collapse(IEnumerable<DateOnly> dates)
    {
        var runs = new List<(DateOnly First, DateOnly Last)>();

        foreach (var day in dates.Distinct().Order())
        {
            if (runs.Count > 0 && runs[^1].Last.AddDays(1) == day)
            {
                runs[^1] = (runs[^1].First, day);
            }
            else
            {
                runs.Add((day, day));
            }
        }

        return runs;
    }
}
