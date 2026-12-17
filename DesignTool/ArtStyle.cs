namespace VibeGame.DesignTool;

/// <summary>The one look shared by everything Claude draws. Follows "Art direction" in design/game-concept.md.</summary>
public static class ArtStyle
{
    public const string Shared = """
        Art direction, shared by every drawing in this original top-down 2D industrial tower-defence game:
        - Slightly cartoony and chunky, with expressive, readable silhouettes and squat, exaggerated proportions.
        - Broadly inspired by the hand-drawn, battle-worn military-industrial feel of run-and-gun arcade games such as
          Metal Slug. Invent original designs; never copy that or any other game's characters, machines or assets.
        - Heavy, used machinery: bolted plates, big rivets, pipes, vents, with a few dents, scratches, rust streaks
          and grime. Add this detail without cluttering the silhouette.
        - Seen from above and slightly in front, so tops dominate and a narrow front face shows height.
        - Lit from the top left. Flat shading in three tones (light, base, shadow) with small hard highlights.
          No gradients.
        - A dark outline (#1B1B22) around each object, width 3, and width 1.5 for details inside it.
        - No text, letters, logos, ground, background, frame or drop shadow.

        Use this palette so materials match everywhere (light / base / shadow):
        - Steel: #B8BCB4 / #848A84 / #565C5C
        - Army olive paint: #9AA464 / #6E7A44 / #48522E
        - Ochre and brass: #F2C45A / #C8902E / #8A5C20
        - Rust and iron ore: #CC7A48 / #A8552F / #6E3620
        - Coal and dark openings: #4A4A52 / #2E2E36 / #1E1E22
        - Lamps and heat: #7CF06A working, #F0A028 waiting, #F0522C hot.
        """;
}
