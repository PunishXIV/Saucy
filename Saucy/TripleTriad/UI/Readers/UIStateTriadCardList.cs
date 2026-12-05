using System.Numerics;
namespace Saucy.TripleTriad.UI;

public class UIStateTriadCardList
{
    public byte cardIndex;
    public Vector2 descriptionPos;
    public Vector2 descriptionSize;
    public byte filterMode;
    public bool isDeckEditMode;
    public byte pageIndex;
    public Vector2 screenPos;
    public Vector2 screenSize;
    public int selectedCardId = -1;

    public GameCardCollectionFilter GetActiveCollectionFilter() =>
        isDeckEditMode
            ? GameCardCollectionFilter.DeckEditDefault
            : filterMode switch
            {
                1 => GameCardCollectionFilter.OnlyOwned,
                2 => GameCardCollectionFilter.OnlyMissing,
                var _ => GameCardCollectionFilter.All
            };
}
