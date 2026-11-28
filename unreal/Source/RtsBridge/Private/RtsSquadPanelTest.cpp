// T40: the squad panel shows stance for any own unit, shape and spacing for a group, and the
// vehicles/infantry order only for a mix; its rows stack above the minimap without overlapping;
// a move body carries the formation only when one is set.
#include "Misc/AutomationTest.h"
#include "RtsMinimapHud.h"
#include "RtsBridgeGameMode.h"

#if WITH_DEV_AUTOMATION_TESTS

IMPLEMENT_SIMPLE_AUTOMATION_TEST(FRtsSquadPanelTest, "RtsBridge.UI.SquadPanel",
	EAutomationTestFlags::EditorContext | EAutomationTestFlags::EngineFilter)

bool FRtsSquadPanelTest::RunTest(const FString& Parameters)
{
	using H = ARtsMinimapHud;
	const FVector2D Vp(1920, 1080);
	TestEqual(TEXT("nothing selected: no panel"), H::SquadButtons(0, 0, 0, TEXT(""), TEXT("none"), TEXT("none"), false, Vp).Num(), 0);

	const TArray<H::FSquadButton> One = H::SquadButtons(1, 1, 0, TEXT("guard"), TEXT("none"), TEXT("none"), false, Vp);
	TestEqual(TEXT("one unit: stance only"), One.Num(), 3);
	TestTrue(TEXT("its stance is lit"), One[0].bActive && !One[1].bActive && !One[2].bActive);

	const TArray<H::FSquadButton> Pair = H::SquadButtons(2, 2, 0, TEXT(""), TEXT("none"), TEXT("wedge"), false, Vp);
	TestEqual(TEXT("two infantry: stance + 5 shapes + spacing, no order row"), Pair.Num(), 9);
	TestTrue(TEXT("no stance lit for a mixed-stance selection"), !Pair[0].bActive && !Pair[1].bActive && !Pair[2].bActive);
	TestTrue(TEXT("wedge lit"), Pair.ContainsByPredicate([](const H::FSquadButton& B) { return B.Value == TEXT("wedge") && B.bActive; }));

	const TArray<H::FSquadButton> Mix = H::SquadButtons(5, 3, 2, TEXT("pursue"), TEXT("vehicles-front"), TEXT("line"), true, Vp);
	TestEqual(TEXT("a mix adds the order row"), Mix.Num(), 12);
	TestTrue(TEXT("vehicles-front lit"), Mix.ContainsByPredicate([](const H::FSquadButton& B) { return B.Kind == H::ESquadKind::Order && B.Value == TEXT("vehicles-front") && B.bActive; }));
	const H::FSquadButton* Spacing = Mix.FindByPredicate([](const H::FSquadButton& B) { return B.Kind == H::ESquadKind::Spacing; });
	TestTrue(TEXT("spacing shows Loose and switches to tight"), Spacing && Spacing->Label == TEXT("Loose") && Spacing->Value == TEXT("tight"));

	bool bAbove = true, bApart = true;
	for (int32 i = 0; i < Mix.Num(); ++i)
	{
		bAbove &= Mix[i].Box.Max.Y <= 1080.0f - 14.0f - 140.0f && Mix[i].Box.Min.X >= 0.0f;
		for (int32 j = i + 1; j < Mix.Num(); ++j)
			bApart &= !Mix[i].Box.Intersect(Mix[j].Box);
	}
	TestTrue(TEXT("rows sit above the minimap"), bAbove);
	TestTrue(TEXT("no two buttons overlap"), bApart);
	TestTrue(TEXT("stance is the bottom row"), Mix[0].Box.Min.Y > Mix.Last().Box.Max.Y);

	TestEqual(TEXT("no formation: plain move body"), ARtsBridgeGameMode::FormationJson(TEXT("none"), TEXT("none"), true), FString());
	TestEqual(TEXT("formation member"), ARtsBridgeGameMode::FormationJson(TEXT("infantry-front"), TEXT("box"), false),
		FString(TEXT("\"formation\":{\"order\":\"infantry-front\",\"shape\":\"box\",\"loose\":false}")));
	return true;
}

#endif
