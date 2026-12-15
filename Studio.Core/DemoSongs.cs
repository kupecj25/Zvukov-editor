namespace Z18.Core;

public static class DemoSongs
{
    public static readonly string[] Names = ["Ukázka – House 124", "Ukázka – Hip-hop 92"];

    public static AudioClip Create(int variant)
    {
        var p = new BeatPattern { Bars = 12 };
        if (variant % 2 == 0)
        {
            p.Bpm = 124;
            for (int i = 0; i < 16; i += 4) p.Steps[0][i] = true;
            p.Steps[1][4] = p.Steps[1][12] = true;
            for (int i = 2; i < 16; i += 4) p.Steps[2][i] = true;
            p.Steps[3][0] = p.Steps[3][3] = p.Steps[3][8] = p.Steps[3][11] = p.Steps[3][14] = true;
            p.Steps[4][0] = p.Steps[4][6] = p.Steps[4][10] = true;
            p.Steps[5][2] = p.Steps[5][7] = p.Steps[5][12] = true;
            p.Notes = [36, 38, 42, 31, 55, 60];
        }
        else
        {
            p.Bpm = 92;
            p.Steps[0][0] = p.Steps[0][7] = p.Steps[0][10] = true;
            p.Steps[1][4] = p.Steps[1][12] = true;
            for (int i = 0; i < 16; i += 2) p.Steps[2][i] = true;
            p.Steps[3][0] = p.Steps[3][7] = p.Steps[3][10] = p.Steps[3][13] = true;
            p.Steps[4][2] = p.Steps[4][8] = p.Steps[4][14] = true;
            p.Steps[5][0] = p.Steps[5][9] = true;
            p.Notes = [36, 38, 42, 28, 50, 57];
        }
        return p.Render();
    }
}
