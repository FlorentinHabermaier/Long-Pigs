using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Name list and naming rules for long pigs.
/// Every long pig gets a real first name at birth (it ends up on the end-screen tally),
/// but how it is SHOWN depends on the act: Act 1 shows the name, Act 2+ shows a unit ID (#0347).
/// The underlying name is never deleted - only hidden. "Every body was somebody."
/// </summary>
public static class LongPigNames
{
    // Ordinary, warm, slightly old-fashioned first names: the cozy surface.
    private static readonly string[] Names =
    {
        "Margaret", "Tommy", "Edith", "Walter", "Rosie", "Arthur", "Mabel", "Frank",
        "Dolly", "Harold", "Agnes", "Benny", "Clara", "Eddie", "Florence", "George",
        "Hazel", "Iris", "Jack", "Lottie", "Martin", "Nell", "Oscar", "Peggy",
        "Ruth", "Sammy", "Thea", "Vera", "Wilbur", "Ada", "Bernard", "Cora",
        "Dennis", "Elsie", "Felix", "Gladys", "Hugo", "Ivy", "Joan", "Leonard",
        "Maisie", "Norman", "Olive", "Percy", "Queenie", "Ronnie", "Sylvia", "Ted",
        "Una", "Victor", "Winnie", "Albert", "Betty", "Cyril", "Daisy", "Ernest",
        "Fay", "Gus", "Hilda", "Ida", "Jim", "Kitty", "Lionel", "May",
        "Nora", "Otto", "Poppy", "Reg", "Sid", "Tilly", "Violet", "Wendy",
        "Yvonne", "Abe", "Bea", "Cecil", "Doris", "Elmer", "Freda", "Gordon",
        "Lily", "Milo", "Pearl", "Stan", "June", "Molly", "Frankie", "Lucy"
    };

    private static readonly List<string> bag = new List<string>();
    private static int generation;

    /// <summary>Total names in the list (one "generation" of unique names).</summary>
    public static int Count => Names.Length;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        bag.Clear();
        generation = 0;
    }

    /// <summary>Resets the name bag. Called automatically by Pen on GameEvents.ActChanged(1) when no pen holds pigs; also reset on domain reload.</summary>
    public static void ResetRun() => ResetStatics();

    /// <summary>
    /// Returns the next name. Names do not repeat until the whole list was used;
    /// after that a generation suffix is added ("Margaret II") so every name stays unique in a run.
    /// </summary>
    public static string Next()
    {
        if (bag.Count == 0)
        {
            bag.AddRange(Names);
            generation++;
        }

        int index = Random.Range(0, bag.Count);
        string name = bag[index];
        bag.RemoveAt(index);

        return generation <= 1 ? name : name + " " + ToRoman(generation);
    }

    /// <summary>Unit ID as Corporate sees it, e.g. "#0347".</summary>
    public static string FormatId(int id) => "#" + id.ToString("0000");

    /// <summary>
    /// How a long pig is labelled in UI for the current act.
    /// Act 1: "Margaret". Act 2: "#0347". Act 3: the ID, with the name occasionally bleeding through.
    /// </summary>
    public static string DisplayName(LongPigData pig)
    {
        if (pig == null) return string.Empty;
        return DisplayName(pig, GameState.Act);
    }

    public static string DisplayName(LongPigData pig, int act)
    {
        if (pig == null) return string.Empty;
        if (string.IsNullOrEmpty(pig.Name)) return FormatId(pig.Id);
        if (act <= 1) return pig.Name;
        if (act == 2) return FormatId(pig.Id);

        // Act 3: the ID, but in about one 0.25 s slice in fifty the real name flickers back (deterministic per pig + time slice).
        int slice = Mathf.FloorToInt(Time.unscaledTime * 4f);
        int hash = (pig.Id * 7919 + slice * 104729) & 0x7fffffff;
        return hash % 50 == 0 ? pig.Name : FormatId(pig.Id);
    }

    private static string ToRoman(int n)
    {
        switch (n)
        {
            case 2: return "II";
            case 3: return "III";
            case 4: return "IV";
            case 5: return "V";
            case 6: return "VI";
            case 7: return "VII";
            case 8: return "VIII";
            case 9: return "IX";
            case 10: return "X";
            default: return n.ToString();
        }
    }
}
