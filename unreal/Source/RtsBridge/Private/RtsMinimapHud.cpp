#include "RtsMinimapHud.h"
#include "RtsBridgeGameMode.h"
#include "RtsSimUnitActor.h"
#include "RtsRtsPlayerController.h"
#include "RtsTerrainActor.h"
#include "Engine/Texture2D.h"
#include "Engine/Canvas.h"
#include "Engine/World.h"
#include "GameFramework/PlayerController.h"
#include "Engine/Engine.h"
#include "Engine/Font.h"
#include "CanvasItem.h"
#include "CanvasTypes.h"

// Minimap orientation matches the camera (yaw -90): left->right = world +X, top->bottom = world +Y.

FVector2D ARtsMinimapHud::ViewportSize() const
{
	int32 W = 0, H = 0;
	if (PlayerOwner)
		PlayerOwner->GetViewportSize(W, H);
	return FVector2D(W, H);
}

void ARtsMinimapHud::DrawHoverTooltip()
{
	// T28: what's under the cursor: name, owner + hp, and what you can do with it.
	const ARtsBridgeGameMode* GM = GetWorld() ? Cast<ARtsBridgeGameMode>(GetWorld()->GetAuthGameMode()) : nullptr;
	float MX, MY;
	if (!GM || !PlayerOwner || !Canvas || !PlayerOwner->GetMousePosition(MX, MY))
		return;
	const FVector2D Vp(Canvas->SizeX, Canvas->SizeY);
	const FVector2D M(MX, MY);
	if (MinimapRect(Vp).ExpandBy(4.0f).IsInside(M))
		return;
	TArray<FString> Lines;
	const int32 Id = GM->PickAnyUnitAt(M);
	if (Id != INDEX_NONE)
		Lines = GM->TooltipLines(Id);
	else
	{
		FVector G;
		if (GM->ScreenToGround(M, G))
		{
			const int32 B = GM->BridgeAt(G);
			if (B != INDEX_NONE)
				Lines = GM->BridgeTooltipLines(B);
		}
	}
	if (Lines.Num() == 0)
		return;
	UFont* Small = GEngine ? GEngine->GetSmallFont() : nullptr;
	float W = 0.0f, LineH = 0.0f;
	for (const FString& S : Lines)
	{
		float Tw = 0.0f, Th = 0.0f;
		GetTextSize(S, Tw, Th, Small, 1.0f);
		W = FMath::Max(W, Tw);
		LineH = FMath::Max(LineH, Th);
	}
	const float Pad = 6.0f;
	const float BoxW = W + Pad * 2.0f, BoxH = LineH * Lines.Num() + Pad * 2.0f;
	const float X = FMath::Min(MX + 18.0f, Vp.X - BoxW - 4.0f);
	const float Y = FMath::Min(MY + 18.0f, Vp.Y - BoxH - 4.0f);
	DrawRect(FLinearColor(0.02f, 0.02f, 0.03f, 0.85f), X, Y, BoxW, BoxH);
	for (int32 i = 0; i < Lines.Num(); ++i)
		DrawText(Lines[i], i == 0 ? FLinearColor(1.0f, 0.9f, 0.55f) : (i == 1 ? FLinearColor(0.8f, 0.8f, 0.8f) : FLinearColor::White),
			X + Pad, Y + Pad + LineH * i, Small, 1.0f);
}

FBox2D ARtsMinimapHud::MinimapRect(const FVector2D& Vp)
{
	const float Margin = 14.0f;
	const float Size = FMath::Clamp(FMath::Min(Vp.X, Vp.Y) * 0.28f, 140.0f, 300.0f);
	const float Aspect = float(ARtsBridgeGameMode::MapCellsH) / float(ARtsBridgeGameMode::MapCellsW);
	const float Wpx = Aspect <= 1.0f ? Size : Size / Aspect;
	const float Hpx = Aspect <= 1.0f ? Size * Aspect : Size;
	const FVector2D Min(Margin, Vp.Y - Margin - Hpx);
	return FBox2D(Min, Min + FVector2D(Wpx, Hpx));
}

FVector2D ARtsMinimapHud::WorldToMinimap(const FBox2D& Rect, const FVector2D& WorldXY) const
{
	const FBox2D Map = ARtsBridgeGameMode::MapWorldBounds();
	const FVector2D T = (WorldXY - Map.Min) / Map.GetSize();
	return Rect.Min + T * Rect.GetSize();
}

bool ARtsMinimapHud::MinimapToWorld(const FVector2D& ScreenPos, FVector2D& OutWorldXY) const
{
	const FVector2D Vp = ViewportSize();
	if (Vp.X <= 0 || Vp.Y <= 0)
		return false;
	const FBox2D Rect = MinimapRect(Vp);
	if (!Rect.IsInside(ScreenPos))
		return false;
	const FBox2D Map = ARtsBridgeGameMode::MapWorldBounds();
	const FVector2D T = (ScreenPos - Rect.Min) / Rect.GetSize();
	OutWorldXY = Map.Min + T * Map.GetSize();
	return true;
}

UTexture2D* ARtsMinimapHud::GetTerrainTexture()
{
	const ARtsBridgeGameMode* GM = GetWorld() ? GetWorld()->GetAuthGameMode<ARtsBridgeGameMode>() : nullptr;
	if (TerrainTex && (!GM || GM->GetTerrainVersion() == TerrainTexVersion))
		return TerrainTex;
	if (!GM || GM->GetTerrainRows().Num() == 0)
		return nullptr;
	TerrainTexVersion = GM->GetTerrainVersion(); // T26: a bridge fell or was mended
	const TArray<FString>& Rows = GM->GetTerrainRows();
	const int32 H = Rows.Num(), W = Rows[0].Len();
	UTexture2D* Tex = UTexture2D::CreateTransient(W, H, PF_B8G8R8A8);
	if (!Tex)
		return nullptr;
	Tex->Filter = TF_Nearest; // crisp cells, no blur at minimap scale
	Tex->SRGB = true;
	FColor* Px = static_cast<FColor*>(Tex->GetPlatformData()->Mips[0].BulkData.Lock(LOCK_READ_WRITE));
	for (int32 Y = 0; Y < H; ++Y)
		for (int32 X = 0; X < W; ++X)
		{
			// Brighter than the 3D tiles so the small map reads at a glance.
			FLinearColor C = ARtsTerrainActor::TileColor(X < Rows[Y].Len() ? Rows[Y][X] : TEXT('~')) * 3.0f;
			C.A = 1.0f;
			Px[Y * W + X] = C.ToFColor(true);
		}
	Tex->GetPlatformData()->Mips[0].BulkData.Unlock();
	Tex->UpdateResource();
	TerrainTex = Tex;
	return TerrainTex;
}

FLinearColor ARtsMinimapHud::MarkerColor(EOrderMarker Kind)
{
	switch (Kind)
	{
	case EOrderMarker::Move:       return FLinearColor(0.3f, 1.0f, 0.4f, 1.0f);  // green
	case EOrderMarker::AttackMove: return FLinearColor(1.0f, 0.55f, 0.1f, 1.0f); // orange
	case EOrderMarker::Attack:     return FLinearColor(1.0f, 0.15f, 0.1f, 1.0f); // red
	default:                       return FLinearColor(0.9f, 0.9f, 0.9f, 1.0f);  // stop: white
	}
}

void ARtsMinimapHud::AddGroundMarker(const FVector2D& WorldXY, EOrderMarker Kind)
{
	FOrderMarker M;
	M.WorldXY = WorldXY;
	M.Kind = Kind;
	M.StartTime = GetWorld() ? GetWorld()->GetRealTimeSeconds() : 0.0;
	Markers.Add(M);
}

void ARtsMinimapHud::AddUnitMarker(int32 SimUnitId, EOrderMarker Kind)
{
	FOrderMarker M;
	M.UnitId = SimUnitId;
	M.Kind = Kind;
	M.StartTime = GetWorld() ? GetWorld()->GetRealTimeSeconds() : 0.0;
	Markers.Add(M);
}

void ARtsMinimapHud::DrawGroundCircle(const FVector2D& C, float RadiusUU, const FLinearColor& Color, float Thickness)
{
	if (!PlayerOwner)
		return;
	constexpr int32 Segs = 24;
	FVector2D Pts[Segs];
	for (int32 i = 0; i < Segs; ++i)
	{
		const float A = 2.0f * PI * i / Segs;
		const FVector W(C.X + RadiusUU * FMath::Cos(A), C.Y + RadiusUU * FMath::Sin(A), 2.0);
		if (!PlayerOwner->ProjectWorldLocationToScreen(W, Pts[i]))
			return;
	}
	for (int32 i = 0; i < Segs; ++i)
	{
		const FVector2D& P = Pts[i];
		const FVector2D& Q = Pts[(i + 1) % Segs];
		DrawLine(P.X, P.Y, Q.X, Q.Y, Color, Thickness);
	}
}

void ARtsMinimapHud::DrawMarkers(const FBox2D& MinimapR)
{
	const double Now = GetWorld() ? GetWorld()->GetRealTimeSeconds() : 0.0;
	Markers.RemoveAll([Now](const FOrderMarker& M) { return Now - M.StartTime > MarkerSeconds; });
	const ARtsBridgeGameMode* GM = GetWorld() ? GetWorld()->GetAuthGameMode<ARtsBridgeGameMode>() : nullptr;
	for (const FOrderMarker& M : Markers)
	{
		FVector2D XY = M.WorldXY;
		float UnitRadius = 0.0f;
		if (M.UnitId != INDEX_NONE)
		{
			const ARtsSimUnitActor* U = GM ? GM->FindUnitActor(M.UnitId) : nullptr;
			if (!U)
				continue; // target gone (died): nothing to point at
			XY = FVector2D(U->GetActorLocation().X, U->GetActorLocation().Y);
			UnitRadius = 55.0f;
		}
		const float T = float((Now - M.StartTime) / MarkerSeconds); // 0..1
		FLinearColor Col = MarkerColor(M.Kind);
		Col.A = 1.0f - T;
		if (UnitRadius > 0.0f)
		{
			// Ring around the unit, pulsing in from slightly larger.
			DrawGroundCircle(XY, UnitRadius * (1.4f - 0.4f * T), Col, 2.5f);
		}
		else
		{
			// Ground ping: ring contracts to the point, inner dot stays.
			DrawGroundCircle(XY, FMath::Lerp(70.0f, 15.0f, T), Col, 2.5f);
			DrawGroundCircle(XY, 8.0f, Col, 2.0f);
			// Same ping on the minimap, so minimap orders are acknowledged where you look.
			const FVector2D P = WorldToMinimap(MinimapR, XY);
			const float R = FMath::Lerp(9.0f, 3.0f, T);
			DrawLine(P.X - R, P.Y, P.X + R, P.Y, Col, 2.0f);
			DrawLine(P.X, P.Y - R, P.X, P.Y + R, Col, 2.0f);
		}
	}
}

void ARtsMinimapHud::DrawHUD()
{
	Super::DrawHUD();
	if (!Canvas)
		return;
	const FVector2D Vp(Canvas->SizeX, Canvas->SizeY);
	LastCanvasSize = Vp; // the controller hit-tests clicks against this, not the window size
	DrawFog(); // under everything else drawn on the view
	DrawStrikes();
	DrawTracers();
	DrawHealthBars();
	DrawDebugOverlays();
	DrawConstructionBars();
	DrawChannelBars();
	DrawRigBars();
	DrawRallyPoints();
	DrawPlacementGhost();
	DrawEconomyBar();
	DrawBuildMenu();
	DrawProductionPanel();
	DrawAbilityBar();
	DrawSquadPanel();
	DrawHoverTooltip();

	// Box-select drag rectangle (screen space, under the minimap).
	if (const ARtsRtsPlayerController* RPC = Cast<ARtsRtsPlayerController>(PlayerOwner))
	{
		FVector2D A, B;
		if (RPC->GetSelectionBox(A, B))
		{
			const FVector2D Mn(FMath::Min(A.X, B.X), FMath::Min(A.Y, B.Y));
			const FVector2D Mx(FMath::Max(A.X, B.X), FMath::Max(A.Y, B.Y));
			const FLinearColor Edge(0.3f, 1.0f, 0.4f, 1.0f);
			DrawRect(FLinearColor(0.3f, 1.0f, 0.4f, 0.12f), Mn.X, Mn.Y, Mx.X - Mn.X, Mx.Y - Mn.Y);
			DrawLine(Mn.X, Mn.Y, Mx.X, Mn.Y, Edge, 1.5f);
			DrawLine(Mx.X, Mn.Y, Mx.X, Mx.Y, Edge, 1.5f);
			DrawLine(Mx.X, Mx.Y, Mn.X, Mx.Y, Edge, 1.5f);
			DrawLine(Mn.X, Mx.Y, Mn.X, Mn.Y, Edge, 1.5f);
		}
	}

	const FBox2D R = MinimapRect(Vp);
	const FVector2D Sz = R.GetSize();

	// Frame + field.
	DrawRect(FLinearColor(0.02f, 0.02f, 0.02f, 0.9f), R.Min.X - 3, R.Min.Y - 3, Sz.X + 6, Sz.Y + 6);
	if (UTexture2D* Tex = GetTerrainTexture())
		DrawTexture(Tex, R.Min.X, R.Min.Y, Sz.X, Sz.Y, 0.0f, 0.0f, 1.0f, 1.0f);
	else
		DrawRect(FLinearColor(0.10f, 0.16f, 0.11f, 1.0f), R.Min.X, R.Min.Y, Sz.X, Sz.Y);
	DrawMinimapFog(R);

	// Units.
	if (const ARtsBridgeGameMode* GM = GetWorld() ? GetWorld()->GetAuthGameMode<ARtsBridgeGameMode>() : nullptr)
	{
		const float Dot = FMath::Max(3.0f, Sz.X / ARtsBridgeGameMode::MapCellsW * 0.45f);
		// T38: ore under the units, one small gold square per live vein.
		const float OreDot = FMath::Max(2.0f, Dot * 0.6f);
		for (const FRtsVeinSnapshot& V : GM->GetVeins())
			if (V.Pool > 0)
			{
				const FVector2D P = WorldToMinimap(R, FVector2D(V.X * ARtsBridgeGameMode::CellUU, V.Y * ARtsBridgeGameMode::CellUU));
				DrawRect(FLinearColor(0.95f, 0.7f, 0.12f), P.X - OreDot * 0.5f, P.Y - OreDot * 0.5f, OreDot, OreDot);
			}
		for (const ARtsSimUnitActor* U : GM->GetUnitActors())
		{
			if (!U)
				continue;
			const FVector L = U->GetActorLocation();
			const FVector2D P = WorldToMinimap(R, FVector2D(L.X, L.Y));
			if (GM->IsSelected(U->GetSimUnitId()))
				DrawRect(FLinearColor::White, P.X - Dot * 0.5f - 1.5f, P.Y - Dot * 0.5f - 1.5f, Dot + 3.0f, Dot + 3.0f);
			DrawRect(ARtsSimUnitActor::FactionColor(U->GetFaction()), P.X - Dot * 0.5f, P.Y - Dot * 0.5f, Dot, Dot);
		}
	}

	DrawMarkers(R);

	// Camera view footprint: viewport corners projected onto the ground plane (Z = 0),
	// then clipped to the map so the box is cut at the edge instead of squashed onto it.
	if (PlayerOwner)
	{
		const FVector2D Corners[4] = { {0, 0}, {Vp.X, 0}, {Vp.X, Vp.Y}, {0, Vp.Y} };
		TArray<FVector2D> Poly;
		for (int32 i = 0; i < 4; ++i)
		{
			FVector Origin, Dir;
			if (!PlayerOwner->DeprojectScreenPositionToWorld(Corners[i].X, Corners[i].Y, Origin, Dir))
			{
				Poly.Reset(); // no footprint this frame (the result screen below still draws)
				break;
			}
			// A ray at or above the horizon never meets the ground: cap it at a long range.
			const double T = (Dir.Z < -1e-3) ? FMath::Min(-Origin.Z / Dir.Z, 50000.0) : 50000.0;
			const FVector Hit = Origin + Dir * T;
			Poly.Add(FVector2D(Hit.X, Hit.Y));
		}
		if (Poly.Num() == 4)
			Poly = ClipToBox(Poly, ARtsBridgeGameMode::MapWorldBounds());
		for (int32 i = 0; i < Poly.Num(); ++i)
		{
			const FVector2D A = WorldToMinimap(R, Poly[i]);
			const FVector2D B = WorldToMinimap(R, Poly[(i + 1) % Poly.Num()]);
			DrawLine(A.X, A.Y, B.X, B.Y, FLinearColor::White, 1.5f);
		}
	}

	DrawMatchScreen(); // T19: last, over everything
}

TArray<FVector2D> ARtsMinimapHud::ClipToBox(const TArray<FVector2D>& In, const FBox2D& Box)
{
	// Sutherland–Hodgman against the four box edges.
	TArray<FVector2D> Out = In;
	for (int32 Edge = 0; Edge < 4 && Out.Num() > 0; ++Edge)
	{
		auto Inside = [&](const FVector2D& P)
		{
			switch (Edge)
			{
			case 0: return P.X >= Box.Min.X;
			case 1: return P.X <= Box.Max.X;
			case 2: return P.Y >= Box.Min.Y;
			default: return P.Y <= Box.Max.Y;
			}
		};
		auto Cross = [&](const FVector2D& A, const FVector2D& B)
		{
			const double Bound = Edge == 0 ? Box.Min.X : Edge == 1 ? Box.Max.X : Edge == 2 ? Box.Min.Y : Box.Max.Y;
			const bool bX = Edge < 2;
			const double DA = (bX ? A.X : A.Y) - Bound, DB = (bX ? B.X : B.Y) - Bound;
			return A + (B - A) * (DA / (DA - DB));
		};
		TArray<FVector2D> Src = MoveTemp(Out);
		Out.Reset();
		for (int32 i = 0; i < Src.Num(); ++i)
		{
			const FVector2D& Cur = Src[i];
			const FVector2D& Prev = Src[(i + Src.Num() - 1) % Src.Num()];
			if (Inside(Cur))
			{
				if (!Inside(Prev)) Out.Add(Cross(Prev, Cur));
				Out.Add(Cur);
			}
			else if (Inside(Prev))
				Out.Add(Cross(Prev, Cur));
		}
	}
	return Out;
}

void ARtsMinimapHud::DrawHealthBars()
{
	const ARtsBridgeGameMode* GM = GetWorld() ? GetWorld()->GetAuthGameMode<ARtsBridgeGameMode>() : nullptr;
	if (!GM)
		return;
	static constexpr float W = 30.0f, H = 4.0f, AboveUU = 70.0f;
	for (const ARtsSimUnitActor* U : GM->GetUnitActors())
	{
		if (!U || U->IsDying())
			continue;
		const bool bSelected = GM->IsSelected(U->GetSimUnitId());
		if (!U->IsDamaged() && !bSelected)
			continue; // full-health, unselected units stay uncluttered
		const FVector S = Project(U->GetActorLocation() + FVector(0.0, 0.0, AboveUU));
		if (S.Z <= 0.0) // behind the camera
			continue;
		const float F = U->GetHealthFraction();
		// Green above half, through yellow, to red when nearly dead.
		const FLinearColor Fill = F > 0.5f
			? FMath::Lerp(FLinearColor(1.0f, 0.85f, 0.1f), FLinearColor(0.2f, 0.9f, 0.25f), (F - 0.5f) * 2.0f)
			: FMath::Lerp(FLinearColor(0.9f, 0.1f, 0.1f), FLinearColor(1.0f, 0.85f, 0.1f), F * 2.0f);
		const float X = S.X - W * 0.5f, Y = S.Y - H * 0.5f;
		DrawRect(FLinearColor(0.0f, 0.0f, 0.0f, 0.75f), X - 1.0f, Y - 1.0f, W + 2.0f, H + 2.0f);
		DrawRect(Fill, X, Y, W * F, H);
	}
	// T29: owned-verb markers above units: a red pip on marked enemies (your Marking pays +25%),
	// a cyan ring on phased units (untargetable, not firing).
	for (const ARtsSimUnitActor* U : GM->GetUnitActors())
	{
		if (!U || U->IsDying())
			continue;
		const FRtsUnitSnapshot* Row = GM->GetUnitRow(U->GetSimUnitId());
		if (!Row || (!Row->bMarked && !Row->IsPhased()))
			continue;
		const FVector S = Project(U->GetActorLocation() + FVector(0.0, 0.0, AboveUU + 18.0));
		if (S.Z <= 0.0)
			continue;
		if (Row->bMarked)
			DrawRect(FLinearColor(1.0f, 0.15f, 0.1f), S.X - 4.0f, S.Y - 4.0f, 8.0f, 8.0f);
		if (Row->IsPhased())
		{
			const FVector C0 = Project(U->GetActorLocation());
			if (C0.Z > 0.0)
				for (int32 i = 0; i < 12; ++i)
				{
					const float A0 = i * PI / 6.0f, A1 = (i + 1) * PI / 6.0f;
					DrawLine(C0.X + 18.0f * FMath::Cos(A0), C0.Y + 9.0f * FMath::Sin(A0),
						C0.X + 18.0f * FMath::Cos(A1), C0.Y + 9.0f * FMath::Sin(A1), FLinearColor(0.3f, 0.95f, 1.0f), 2.0f);
				}
		}
	}

	// T26: damaged (still standing) bridges get a wider bar over their middle cell.
	const float C = ARtsBridgeGameMode::CellUU;
	for (const FRtsBridgeSnapshot& B : GM->GetBridges())
	{
		if (B.bBroken || B.Hp >= B.MaxHp || B.Cells.Num() == 0 || B.MaxHp <= 0.0)
			continue;
		const FIntPoint Mid = B.Cells[B.Cells.Num() / 2];
		const FVector S = Project(FVector((Mid.X + 0.5f) * C, (Mid.Y + 0.5f) * C, 60.0f));
		if (S.Z <= 0.0)
			continue;
		const float F = float(B.Hp / B.MaxHp);
		const float BW = 50.0f;
		const float X = S.X - BW * 0.5f, Y = S.Y - H * 0.5f;
		DrawRect(FLinearColor(0.0f, 0.0f, 0.0f, 0.75f), X - 1.0f, Y - 1.0f, BW + 2.0f, H + 2.0f);
		DrawRect(FLinearColor(0.85f, 0.6f, 0.3f), X, Y, BW * F, H);
	}
}

void ARtsMinimapHud::AddTracer(const FVector& From, const FVector& To, int32 ShooterFaction)
{
	if (Tracers.Num() >= MaxTracers)
		Tracers.RemoveAt(0, 1, EAllowShrinking::No);
	FTracer T;
	// Gun height, and start/end at the cube's edge rather than its centre.
	const FVector Up(0.0, 0.0, 15.0);
	const FVector Dir = (To - From).GetSafeNormal2D();
	T.From = From + Up + Dir * 30.0;
	T.To = To + Up - Dir * 20.0;
	// Warm white tinted toward the shooter's faction: readable on any terrain.
	T.Color = FMath::Lerp(FLinearColor(1.0f, 0.95f, 0.8f), ARtsSimUnitActor::FactionColor(ShooterFaction), 0.45f);
	T.StartTime = GetWorld() ? GetWorld()->GetRealTimeSeconds() : 0.0;
	Tracers.Add(T);
}

void ARtsMinimapHud::DrawTracers()
{
	if (!PlayerOwner)
		return;
	const double Now = GetWorld() ? GetWorld()->GetRealTimeSeconds() : 0.0;
	Tracers.RemoveAll([Now](const FTracer& T) { return Now - T.StartTime > TracerSeconds; });
	for (const FTracer& T : Tracers)
	{
		FVector2D A, B;
		if (!PlayerOwner->ProjectWorldLocationToScreen(T.From, A) || !PlayerOwner->ProjectWorldLocationToScreen(T.To, B))
			continue;
		const float Age = float((Now - T.StartTime) / TracerSeconds); // 0..1
		// Faint full line: who is shooting whom, fading out.
		FLinearColor Line = T.Color;
		Line.A = 0.55f * (1.0f - Age);
		DrawLine(A.X, A.Y, B.X, B.Y, Line, 1.0f);
		// Bright streak that travels shooter -> target in the first 40% of the life.
		const float Travel = FMath::Clamp(Age / 0.4f, 0.0f, 1.0f);
		if (Travel < 1.0f)
		{
			const FVector2D Head = FMath::Lerp(A, B, Travel);
			const FVector2D Tail = FMath::Lerp(A, B, FMath::Max(0.0f, Travel - 0.35f));
			DrawLine(Tail.X, Tail.Y, Head.X, Head.Y, T.Color, 2.5f);
		}
		// Muzzle flash at the shooter (first quarter of the life).
		if (Age < 0.25f)
		{
			const float S = 7.0f * (1.0f - Age * 4.0f) + 2.0f;
			DrawRect(FLinearColor(1.0f, 0.9f, 0.5f, 0.9f), A.X - S * 0.5f, A.Y - S * 0.5f, S, S);
		}
		// Hit spark on the target once the streak arrives.
		if (Travel >= 1.0f)
		{
			const float HitAge = (Age - 0.4f) / 0.6f; // 0..1
			const float S = 3.0f + 6.0f * HitAge;
			FLinearColor Spark(1.0f, 0.6f, 0.2f, 1.0f - HitAge);
			DrawLine(B.X - S, B.Y, B.X + S, B.Y, Spark, 2.0f);
			DrawLine(B.X, B.Y - S, B.X, B.Y + S, Spark, 2.0f);
		}
	}
}

ARtsMinimapHud::FMatchScreenLayout ARtsMinimapHud::MatchScreenLayout(const FVector2D& Viewport, bool bCanRestart)
{
	FMatchScreenLayout L;
	const FVector2D PanelSize(FMath::Min(460.0, Viewport.X - 32.0), 300.0);
	const FVector2D C = Viewport * 0.5;
	L.Panel = FBox2D(C - PanelSize * 0.5, C + PanelSize * 0.5);
	const FVector2D Btn(160.0, 44.0);
	const double BtnY = L.Panel.Max.Y - 28.0 - Btn.Y;
	const double Gap = 20.0;
	if (bCanRestart)
	{
		L.PlayAgain = FBox2D(FVector2D(C.X - Gap * 0.5 - Btn.X, BtnY), FVector2D(C.X - Gap * 0.5, BtnY + Btn.Y));
		L.Quit = FBox2D(FVector2D(C.X + Gap * 0.5, BtnY), FVector2D(C.X + Gap * 0.5 + Btn.X, BtnY + Btn.Y));
	}
	else
	{
		L.PlayAgain = FBox2D(ForceInit); // not offered
		L.Quit = FBox2D(FVector2D(C.X - Btn.X * 0.5, BtnY), FVector2D(C.X + Btn.X * 0.5, BtnY + Btn.Y));
	}
	return L;
}

ARtsMinimapHud::EMatchScreenButton ARtsMinimapHud::MatchScreenHit(const FVector2D& Viewport, const FVector2D& Pos, bool bCanRestart)
{
	const FMatchScreenLayout L = MatchScreenLayout(Viewport, bCanRestart);
	if (L.PlayAgain.bIsValid && L.PlayAgain.IsInside(Pos))
		return EMatchScreenButton::PlayAgain;
	if (L.Quit.IsInside(Pos))
		return EMatchScreenButton::Quit;
	return EMatchScreenButton::None;
}

void ARtsMinimapHud::DrawCentredText(const FString& Text, UFont* Font, float CentreX, float Y, float Scale, const FLinearColor& Color)
{
	float W = 0.0f, H = 0.0f;
	GetTextSize(Text, W, H, Font, Scale);
	DrawText(Text, Color, CentreX - W * 0.5f, Y, Font, Scale);
}

void ARtsMinimapHud::DrawButton(const FBox2D& R, const FString& Label, bool bHover, float Alpha)
{
	const FVector2D S = R.GetSize();
	const FLinearColor Fill = bHover ? FLinearColor(0.30f, 0.34f, 0.40f, 0.95f * Alpha) : FLinearColor(0.16f, 0.18f, 0.22f, 0.95f * Alpha);
	const FLinearColor Edge(0.85f, 0.85f, 0.85f, (bHover ? 1.0f : 0.5f) * Alpha);
	DrawRect(Fill, R.Min.X, R.Min.Y, S.X, S.Y);
	DrawLine(R.Min.X, R.Min.Y, R.Max.X, R.Min.Y, Edge, 1.5f);
	DrawLine(R.Max.X, R.Min.Y, R.Max.X, R.Max.Y, Edge, 1.5f);
	DrawLine(R.Max.X, R.Max.Y, R.Min.X, R.Max.Y, Edge, 1.5f);
	DrawLine(R.Min.X, R.Max.Y, R.Min.X, R.Min.Y, Edge, 1.5f);
	UFont* Font = GEngine ? GEngine->GetMediumFont() : nullptr;
	float W = 0.0f, H = 0.0f;
	GetTextSize(Label, W, H, Font, 1.0f);
	DrawText(Label, FLinearColor(1, 1, 1, Alpha), R.GetCenter().X - W * 0.5f, R.GetCenter().Y - H * 0.5f, Font, 1.0f);
}

ARtsMinimapHud::FFactionPickLayout ARtsMinimapHud::FactionPickLayout(const FVector2D& Viewport)
{
	FFactionPickLayout L;
	const FVector2D PanelSize(FMath::Min(460.0, Viewport.X - 32.0), 360.0);
	const FVector2D C = Viewport * 0.5;
	L.Panel = FBox2D(C - PanelSize * 0.5, C + PanelSize * 0.5);
	const FVector2D Btn(FMath::Min(320.0, PanelSize.X - 40.0), 64.0);
	const double Top = L.Panel.Min.Y + 96.0, Step = Btn.Y + 16.0;
	for (int32 i = 0; i < 3; ++i)
		L.Faction[i] = FBox2D(FVector2D(C.X - Btn.X * 0.5, Top + Step * i), FVector2D(C.X + Btn.X * 0.5, Top + Step * i + Btn.Y));
	return L;
}

int32 ARtsMinimapHud::FactionPickHit(const FVector2D& Viewport, const FVector2D& Pos)
{
	const FFactionPickLayout L = FactionPickLayout(Viewport);
	for (int32 i = 0; i < 3; ++i)
		if (L.Faction[i].IsInside(Pos))
			return i;
	return -1;
}

void ARtsMinimapHud::DrawFactionPick()
{
	const FVector2D Vp(Canvas->SizeX, Canvas->SizeY);
	const FFactionPickLayout L = FactionPickLayout(Vp);
	DrawRect(FLinearColor(0.0f, 0.0f, 0.0f, 0.45f), 0.0f, 0.0f, Vp.X, Vp.Y);
	const FVector2D PS = L.Panel.GetSize();
	DrawRect(FLinearColor(0.05f, 0.06f, 0.08f, 0.92f), L.Panel.Min.X, L.Panel.Min.Y, PS.X, PS.Y);
	UFont* Large = GEngine ? GEngine->GetLargeFont() : nullptr;
	UFont* Small = GEngine ? GEngine->GetSmallFont() : nullptr;
	DrawCentredText(TEXT("Choose your faction"), Large, L.Panel.GetCenter().X, L.Panel.Min.Y + 26.0f, 1.6f, FLinearColor::White);
	// docs/factions/CONTEXT.md: each faction's axis
	static const TCHAR* Axis[3] = { TEXT("Precision & information"), TEXT("Mass & attrition"), TEXT("Exotic tech & mobility") };
	FVector2D Mouse(-1, -1);
	if (PlayerOwner)
	{
		float MX, MY;
		if (PlayerOwner->GetMousePosition(MX, MY))
			Mouse = FVector2D(MX, MY);
	}
	for (int32 i = 0; i < 3; ++i)
	{
		const FBox2D& B = L.Faction[i];
		DrawButton(B, ARtsBridgeGameMode::FactionName(i), B.IsInside(Mouse), 1.0f);
		DrawRect(ARtsSimUnitActor::FactionColor(i), B.Min.X, B.Min.Y, 6.0f, B.GetSize().Y); // your units' colour
		DrawCentredText(Axis[i], Small, B.GetCenter().X, B.Max.Y - 18.0f, 1.0f, FLinearColor(0.75f, 0.75f, 0.75f));
	}
}

void ARtsMinimapHud::DrawMatchScreen()
{
	const ARtsBridgeGameMode* GM = GetWorld() ? GetWorld()->GetAuthGameMode<ARtsBridgeGameMode>() : nullptr;
	if (!GM || !GM->IsMatchScreenUp() || !Canvas)
		return;
	if (GM->IsFactionPickUp())
	{
		DrawFactionPick();
		return;
	}
	const float A = GM->MatchScreenAlpha();
	const FVector2D Vp(Canvas->SizeX, Canvas->SizeY);
	const bool bCanRestart = GM->CanRestart();
	const FMatchScreenLayout L = MatchScreenLayout(Vp, bCanRestart);

	// Dim the battlefield (it keeps running underneath), then the panel.
	DrawRect(FLinearColor(0.0f, 0.0f, 0.0f, 0.45f * A), 0.0f, 0.0f, Vp.X, Vp.Y);
	const FVector2D PS = L.Panel.GetSize();
	DrawRect(FLinearColor(0.05f, 0.06f, 0.08f, 0.92f * A), L.Panel.Min.X, L.Panel.Min.Y, PS.X, PS.Y);

	const int32 Winner = GM->GetMatchWinner();
	const int32 Me = ARtsBridgeGameMode::PlayerFaction;
	const FString Title = Winner == Me ? TEXT("VICTORY") : Winner < 0 ? TEXT("DRAW") : TEXT("DEFEAT");
	const FLinearColor TitleColor = Winner == Me ? FLinearColor(0.35f, 0.95f, 0.45f, A)
		: Winner < 0 ? FLinearColor(0.9f, 0.85f, 0.4f, A) : FLinearColor(0.95f, 0.3f, 0.25f, A);
	DrawRect(FLinearColor(TitleColor.R, TitleColor.G, TitleColor.B, A), L.Panel.Min.X, L.Panel.Min.Y, PS.X, 4.0f);
	const float Cx = L.Panel.GetCenter().X;
	UFont* Large = GEngine ? GEngine->GetLargeFont() : nullptr;
	UFont* Medium = GEngine ? GEngine->GetMediumFont() : nullptr;
	DrawCentredText(Title, Large, Cx, L.Panel.Min.Y + 26.0f, 2.2f, TitleColor);

	// Match time from the sim's end tick (20 t/s), and each side's losses.
	const int64 Secs = FMath::Max<int64>(0, GM->GetMatchEndTick()) / 20;
	const FLinearColor Body(0.85f, 0.85f, 0.85f, A);
	DrawCentredText(FString::Printf(TEXT("Match time  %lld:%02lld"), Secs / 60, Secs % 60), Medium, Cx, L.Panel.Min.Y + 104.0f, 1.0f, Body);
	const int32 AllLost = GM->GetLost(0) + GM->GetLost(1) + GM->GetLost(2);
	const int32 AllFielded = GM->GetFielded(0) + GM->GetFielded(1) + GM->GetFielded(2);
	DrawCentredText(FString::Printf(TEXT("Your forces lost  %d of %d"), GM->GetLost(Me), GM->GetFielded(Me)), Medium, Cx, L.Panel.Min.Y + 134.0f, 1.0f, Body);
	DrawCentredText(FString::Printf(TEXT("Enemy forces destroyed  %d of %d"), AllLost - GM->GetLost(Me), AllFielded - GM->GetFielded(Me)), Medium, Cx, L.Panel.Min.Y + 160.0f, 1.0f, Body);

	FVector2D Mouse(-1, -1);
	if (PlayerOwner)
	{
		float MX, MY;
		if (PlayerOwner->GetMousePosition(MX, MY))
			Mouse = FVector2D(MX, MY);
	}
	if (L.PlayAgain.bIsValid)
		DrawButton(L.PlayAgain, TEXT("Play again"), L.PlayAgain.IsInside(Mouse), A);
	DrawButton(L.Quit, TEXT("Quit"), L.Quit.IsInside(Mouse), A);
}

void ARtsMinimapHud::DrawDebugOverlays()
{
	const ARtsBridgeGameMode* GM = GetWorld() ? GetWorld()->GetAuthGameMode<ARtsBridgeGameMode>() : nullptr;
	if (!GM || !PlayerOwner || !Canvas)
		return;
	const float Dt = GetWorld()->GetDeltaSeconds();
	if (Dt > 0.0f)
		FpsAvg = FpsAvg <= 0.0 ? 1.0 / Dt : FMath::Lerp(FpsAvg, 1.0 / Dt, 0.05);

	// Paths and targets: the selection, or everyone when nothing is selected.
	const TSet<int32>& Sel = GM->GetSelectedIds();
	auto Shown = [&Sel](int32 Id) { return Sel.Num() == 0 || Sel.Contains(Id); };
	auto Proj = [this](const FVector& W, FVector2D& Out) { return PlayerOwner->ProjectWorldLocationToScreen(W, Out); };
	UFont* Small = GEngine ? GEngine->GetSmallFont() : nullptr;

	int32 PerFaction[3] = {0, 0, 0};
	for (const ARtsSimUnitActor* U : GM->GetUnitActors())
	{
		if (!U)
			continue;
		if (U->GetFaction() >= 0) // T28: neutral structures are nobody's
			PerFaction[FMath::Min(U->GetFaction(), 2)]++;
		const FRtsDebugUnit* D = GM->GetDebugUnit(U->GetSimUnitId());
		if (!D)
			continue;
		const FVector At = U->GetActorLocation();

		if (GM->IsDebugOn(ARtsBridgeGameMode::DebugPaths) && Shown(D->Id) && D->Path.Num() > 0)
		{
			const FLinearColor PathCol(0.2f, 0.85f, 1.0f, 0.85f);
			FVector2D Prev;
			bool bPrev = Proj(FVector(At.X, At.Y, 5.0), Prev);
			for (const FVector2D& P : D->Path)
			{
				FVector2D S;
				const bool bS = Proj(FVector(P.X * ARtsBridgeGameMode::CellUU, P.Y * ARtsBridgeGameMode::CellUU, 5.0), S);
				if (bS && bPrev)
					DrawLine(Prev.X, Prev.Y, S.X, S.Y, PathCol, 1.5f);
				if (bS)
					DrawRect(PathCol, S.X - 2.0f, S.Y - 2.0f, 4.0f, 4.0f);
				Prev = S;
				bPrev = bS;
			}
		}

		if (GM->IsDebugOn(ARtsBridgeGameMode::DebugTargets) && Shown(D->Id) && D->Target != INDEX_NONE)
			if (const ARtsSimUnitActor* T = GM->FindUnitActor(D->Target))
			{
				FVector2D A, B;
				if (Proj(At, A) && Proj(T->GetActorLocation(), B))
				{
					DrawLine(A.X, A.Y, B.X, B.Y, FLinearColor(1.0f, 0.35f, 0.2f, 0.9f), 1.5f);
					DrawRect(FLinearColor(1.0f, 0.35f, 0.2f, 0.9f), B.X - 3.0f, B.Y - 3.0f, 6.0f, 6.0f);
				}
			}

		if (GM->IsDebugOn(ARtsBridgeGameMode::DebugLabels))
		{
			FVector2D S;
			if (Proj(At - FVector(0.0, 0.0, 45.0), S))
			{
				const FString Label = FString::Printf(TEXT("%s #%d %s"), *GM->DisplayName(D->Id), D->Id, *D->State);
				float W = 0.0f, H = 0.0f;
				GetTextSize(Label, W, H, Small, 1.0f);
				DrawRect(FLinearColor(0.0f, 0.0f, 0.0f, 0.55f), S.X - W * 0.5f - 2.0f, S.Y, W + 4.0f, H);
				DrawText(Label, FLinearColor::White, S.X - W * 0.5f, S.Y, Small, 1.0f);
			}
		}
	}

	if (GM->IsDebugOn(ARtsBridgeGameMode::DebugStats))
	{
		const TArray<FString> Lines = {
			FString::Printf(TEXT("tick %d   (20 t/s, sim time %.1f s)"), GM->GetSimTick(), GM->GetSimTick() / 20.0),
			FString::Printf(TEXT("sim step %.3f ms   round trip %.3f ms"), GM->GetStepMs(), GM->GetRoundTripMs()),
			FString::Printf(TEXT("units %d   (yours %d, enemy %d)"), GM->GetUnitActors().Num(), PerFaction[ARtsBridgeGameMode::PlayerFaction],
				PerFaction[0] + PerFaction[1] + PerFaction[2] - PerFaction[ARtsBridgeGameMode::PlayerFaction]),
			FString::Printf(TEXT("%.0f fps   selected %d"), FpsAvg, Sel.Num()),
			TEXT("F4 debug overlays on/off"),
		};
		float Y = 12.0f;
		const float X = 12.0f;
		float MaxW = 0.0f, LineH = 0.0f;
		for (const FString& L : Lines)
		{
			float W = 0.0f, H = 0.0f;
			GetTextSize(L, W, H, Small, 1.0f);
			MaxW = FMath::Max(MaxW, W);
			LineH = FMath::Max(LineH, H);
		}
		DrawRect(FLinearColor(0.0f, 0.0f, 0.0f, 0.6f), X - 6.0f, Y - 4.0f, MaxW + 12.0f, LineH * Lines.Num() + 8.0f);
		for (int32 i = 0; i < Lines.Num(); ++i)
			DrawText(Lines[i], i == Lines.Num() - 1 ? FLinearColor(0.7f, 0.7f, 0.7f) : FLinearColor(0.4f, 1.0f, 0.5f),
				X, Y + LineH * i, Small, 1.0f);
	}
}

ARtsMinimapHud::FEconomyBarText ARtsMinimapHud::EconomyBarText(int32 Credits, int32 PowerSupply, int32 PowerDraw)
{
	auto Group = [](int32 V)
	{
		FString Digits = FString::Printf(TEXT("%d"), FMath::Abs(V));
		FString Out;
		for (int32 i = 0; i < Digits.Len(); ++i)
		{
			if (i > 0 && (Digits.Len() - i) % 3 == 0)
				Out.AppendChar(TEXT(','));
			Out.AppendChar(Digits[i]);
		}
		return V < 0 ? TEXT("-") + Out : Out;
	};
	FEconomyBarText T;
	T.Credits = FString::Printf(TEXT("Credits  %s"), *Group(Credits));
	T.Power = FString::Printf(TEXT("Power  %d / %d"), PowerDraw, PowerSupply);
	T.bLowPower = PowerSupply - PowerDraw < 0;
	if (T.bLowPower)
		T.Power += TEXT("   LOW POWER");
	return T;
}

void ARtsMinimapHud::DrawEconomyBar()
{
	// T35: your (faction 0) credits and power, top centre. Snapshot values only.
	const ARtsBridgeGameMode* GM = GetWorld() ? GetWorld()->GetAuthGameMode<ARtsBridgeGameMode>() : nullptr;
	const FRtsFactionSnapshot* F = GM ? GM->GetFactionState(ARtsBridgeGameMode::PlayerFaction) : nullptr;
	if (!F || !Canvas)
		return;
	const double Now = GetWorld()->GetRealTimeSeconds();
	if (LastCredits != INT32_MIN && F->Credits != LastCredits)
	{
		CreditsDelta = F->Credits - LastCredits;
		CreditsDeltaUntil = Now + 1.2;
	}
	LastCredits = F->Credits;

	const FEconomyBarText T = EconomyBarText(F->Credits, F->PowerSupply, F->PowerDraw);
	UFont* Font = GEngine ? GEngine->GetMediumFont() : nullptr;
	const float Scale = 1.0f;
	float CW = 0.0f, CH = 0.0f, PW = 0.0f, PH = 0.0f;
	GetTextSize(T.Credits, CW, CH, Font, Scale);
	GetTextSize(T.Power, PW, PH, Font, Scale);
	const float Gap = 36.0f, Pad = 10.0f;
	const float W = CW + Gap + PW + Pad * 2.0f;
	const float H = FMath::Max(CH, PH) + 8.0f;
	const float X = (Canvas->SizeX - W) * 0.5f;
	const float Y = 8.0f;
	const FLinearColor Back = T.bLowPower ? FLinearColor(0.35f, 0.02f, 0.02f, 0.8f) : FLinearColor(0.0f, 0.0f, 0.0f, 0.65f);
	DrawRect(Back, X, Y, W, H);
	DrawText(T.Credits, FLinearColor(1.0f, 0.86f, 0.35f), X + Pad, Y + 4.0f, Font, Scale);
	DrawText(T.Power, T.bLowPower ? FLinearColor(1.0f, 0.3f, 0.25f) : FLinearColor(0.55f, 0.85f, 1.0f),
		X + Pad + CW + Gap, Y + 4.0f, Font, Scale);
	if (Now < CreditsDeltaUntil && CreditsDelta != 0)
	{
		const float A = static_cast<float>(FMath::Clamp((CreditsDeltaUntil - Now) / 0.4, 0.0, 1.0));
		const FString D = FString::Printf(TEXT("%+d"), CreditsDelta);
		DrawText(D, CreditsDelta > 0 ? FLinearColor(0.4f, 1.0f, 0.45f, A) : FLinearColor(1.0f, 0.45f, 0.35f, A),
			X + Pad, Y + H + 2.0f, Font, Scale);
	}
}

// ---- T36: build sidebar, placement ghost, construction bars ---------------------------------

namespace
{
	constexpr float MenuW = 240.0f, MenuMargin = 10.0f, MenuTop = 48.0f, MenuPad = 8.0f;
	constexpr float MenuHeader = 26.0f, MenuHint = 22.0f, MenuDeployH = 36.0f, MenuEntryH = 40.0f, MenuGap = 4.0f;
}

ARtsMinimapHud::FBuildMenuLayout ARtsMinimapHud::BuildMenuLayout(const FVector2D& Vp, int32 NumEntries, bool bShowDeploy)
{
	FBuildMenuLayout L;
	const float X0 = Vp.X - MenuMargin - MenuW;
	float Y = MenuTop + MenuHeader;
	if (bShowDeploy)
	{
		if (NumEntries == 0)
			Y += MenuHint;
		L.Deploy = FBox2D(FVector2D(X0 + MenuPad, Y), FVector2D(X0 + MenuW - MenuPad, Y + MenuDeployH));
		Y += MenuDeployH + MenuGap;
	}
	for (int32 i = 0; i < NumEntries; ++i)
	{
		L.Entries.Add(FBox2D(FVector2D(X0 + MenuPad, Y), FVector2D(X0 + MenuW - MenuPad, Y + MenuEntryH)));
		Y += MenuEntryH + MenuGap;
	}
	L.Panel = FBox2D(FVector2D(X0, MenuTop), FVector2D(X0 + MenuW, Y + MenuPad - MenuGap));
	return L;
}

int32 ARtsMinimapHud::BuildMenuHit(const FVector2D& Vp, int32 NumEntries, bool bShowDeploy, const FVector2D& Pos)
{
	const FBuildMenuLayout L = BuildMenuLayout(Vp, NumEntries, bShowDeploy);
	if (!L.Panel.IsInside(Pos))
		return BuildMenuNone;
	if (L.Deploy.bIsValid && L.Deploy.IsInside(Pos))
		return BuildMenuDeploy;
	for (int32 i = 0; i < L.Entries.Num(); ++i)
		if (L.Entries[i].IsInside(Pos))
			return i;
	return BuildMenuPanel;
}

bool ARtsMinimapHud::BuildMenuShape(ARtsBridgeGameMode& GM, int32& OutEntries, bool& bOutDeploy)
{
	const bool bBase = GM.HasOwnBuildings();
	bOutDeploy = GM.HasOwnMcv();
	OutEntries = bBase ? GM.GetBuildOptions().Num() : 0;
	return bBase || bOutDeploy;
}

FString ARtsMinimapHud::PlaceReasonText(const FString& Reason)
{
	if (Reason == TEXT("ok")) return TEXT("");
	if (Reason == TEXT("prereq")) return TEXT("Needs a prerequisite building");
	if (Reason == TEXT("blocked")) return TEXT("Can't build there");
	if (Reason == TEXT("occupied")) return TEXT("Something is in the way");
	if (Reason == TEXT("radius")) return TEXT("Too far from your base");
	if (Reason == TEXT("credits")) return TEXT("Not enough credits");
	if (Reason == TEXT("wrong_faction")) return TEXT("Not your faction's building");
	if (Reason == TEXT("water")) return TEXT("Must be built on water");
	if (Reason == TEXT("shore")) return TEXT("Must be next to the shore");
	return Reason;
}

void ARtsMinimapHud::DrawBuildMenu()
{
	ARtsBridgeGameMode* GM = GetWorld() ? GetWorld()->GetAuthGameMode<ARtsBridgeGameMode>() : nullptr;
	if (!GM || !Canvas || GM->IsMatchScreenUp())
		return;
	int32 N = 0;
	bool bDeploy = false;
	if (!BuildMenuShape(*GM, N, bDeploy))
		return;
	const FVector2D Vp(Canvas->SizeX, Canvas->SizeY);
	const FBuildMenuLayout L = BuildMenuLayout(Vp, N, bDeploy);
	const FVector2D PS = L.Panel.GetSize();
	DrawRect(FLinearColor(0.03f, 0.04f, 0.06f, 0.85f), L.Panel.Min.X, L.Panel.Min.Y, PS.X, PS.Y);
	UFont* Font = GEngine ? GEngine->GetMediumFont() : nullptr;
	UFont* Small = GEngine ? GEngine->GetSmallFont() : nullptr;
	DrawText(TEXT("Build"), FLinearColor(0.9f, 0.9f, 0.9f), L.Panel.Min.X + MenuPad, L.Panel.Min.Y + 4.0f, Font, 1.0f);

	float MX = -1.0f, MY = -1.0f;
	if (PlayerOwner)
		PlayerOwner->GetMousePosition(MX, MY);
	const FVector2D Mouse(MX, MY);

	FString Placing;
	FIntPoint Cell;
	if (const ARtsRtsPlayerController* RPC = Cast<ARtsRtsPlayerController>(PlayerOwner))
		RPC->GetPlacement(Placing, Cell);

	if (L.Deploy.bIsValid)
	{
		if (N == 0)
			DrawText(TEXT("Deploy your MCV to found a base (E)"), FLinearColor(1.0f, 0.86f, 0.35f),
				L.Panel.Min.X + MenuPad, L.Panel.Min.Y + MenuHeader, Small, 1.0f);
		DrawButton(L.Deploy, GM->SelectionHasMcv() ? TEXT("Deploy MCV  (E)") : TEXT("Select + deploy MCV"),
			L.Deploy.IsInside(Mouse), 1.0f);
	}

	const TArray<ARtsBridgeGameMode::FBuildOption>& Opts = N > 0 ? GM->GetBuildOptions() : TArray<ARtsBridgeGameMode::FBuildOption>();
	FVector2D PowerTip(-1.0f, -1.0f); // set while the mouse is on a low-power bolt
	for (int32 i = 0; i < L.Entries.Num() && i < Opts.Num(); ++i)
	{
		const ARtsBridgeGameMode::FBuildOption& O = Opts[i];
		const FBox2D& R = L.Entries[i];
		const FVector2D S = R.GetSize();
		const bool bOn = O.IsEnabled();
		const bool bHover = R.IsInside(Mouse);
		const bool bActive = O.BuildingId == Placing;
		FLinearColor Fill = bOn ? FLinearColor(0.14f, 0.17f, 0.22f, 0.95f) : FLinearColor(0.08f, 0.08f, 0.09f, 0.9f);
		if (bOn && bHover) Fill = FLinearColor(0.24f, 0.29f, 0.36f, 0.95f);
		if (bActive) Fill = FLinearColor(0.15f, 0.35f, 0.18f, 0.95f);
		DrawRect(Fill, R.Min.X, R.Min.Y, S.X, S.Y);
		const FLinearColor TextCol = bOn ? FLinearColor::White : FLinearColor(0.5f, 0.5f, 0.5f);
		DrawText(O.Name, TextCol, R.Min.X + 6.0f, R.Min.Y + 3.0f, Font, 1.0f);
		const FString CostText = FString::Printf(TEXT("$%d"), O.Cost);
		float CW = 0.0f, CH = 0.0f;
		GetTextSize(CostText, CW, CH, Font, 1.0f);
		DrawText(CostText, O.bAffordable ? FLinearColor(1.0f, 0.86f, 0.35f) : FLinearColor(1.0f, 0.4f, 0.3f),
			R.Max.X - 6.0f - CW, R.Min.Y + 3.0f, Font, 1.0f);
		if (O.bPrereqOk && O.bPowerWarn)
		{
			// low-power warning: an orange bolt left of the cost (hover it for the reason), so
			// the description line stays readable
			const float BX = R.Max.X - 6.0f - CW - 14.0f, BY = R.Min.Y + 4.0f;
			const FLinearColor Bolt(1.0f, 0.62f, 0.12f);
			DrawLine(BX + 7.0f, BY, BX + 2.0f, BY + 8.0f, Bolt, 2.0f);
			DrawLine(BX + 2.0f, BY + 8.0f, BX + 8.0f, BY + 8.0f, Bolt, 2.0f);
			DrawLine(BX + 8.0f, BY + 8.0f, BX + 3.0f, BY + 16.0f, Bolt, 2.0f);
			if (FBox2D(FVector2D(BX - 3.0f, BY - 2.0f), FVector2D(BX + 12.0f, BY + 18.0f)).IsInside(Mouse))
				PowerTip = FVector2D(Mouse.X, Mouse.Y);
		}
		FString Sub;
		FLinearColor SubCol(0.7f, 0.7f, 0.7f);
		if (!O.bPrereqOk)
		{
			Sub = O.PrereqName.IsEmpty() ? TEXT("needs a prerequisite") : FString::Printf(TEXT("needs %s"), *O.PrereqName);
			SubCol = FLinearColor(0.8f, 0.55f, 0.35f);
		}
		else // can't afford: the cost is red; low power: the bolt
		{
			// what it does (content `description`); naval/offshore in blue: they go on water
			Sub = !O.Description.IsEmpty() ? O.Description : O.bNeedsWater ? FString(TEXT("builds on water by the shore")) : FString();
			SubCol = O.bNeedsWater ? FLinearColor(0.45f, 0.7f, 1.0f) : FLinearColor(0.72f, 0.74f, 0.78f);
		}
		if (!Sub.IsEmpty())
		{
			float SW = 0.0f, SH = 0.0f;
			GetTextSize(Sub, SW, SH, Small, 1.0f);
			const float Fit = SW > 0.0f ? FMath::Min(1.0f, (S.X - 12.0f) / SW) : 1.0f; // shrink a long line to the row
			DrawText(Sub, SubCol, R.Min.X + 6.0f, R.Min.Y + 22.0f, Small, Fit);
		}
	}
	if (PowerTip.X >= 0.0f)
	{
		const FString Tip = TEXT("Will cause low power: build a power generator first");
		float TW = 0.0f, TH = 0.0f;
		GetTextSize(Tip, TW, TH, Font, 1.0f);
		const float TX = FMath::Min(PowerTip.X + 16.0f, Canvas->SizeX - TW - 14.0f), TY = PowerTip.Y + 14.0f;
		DrawRect(FLinearColor(0.0f, 0.0f, 0.0f, 0.85f), TX, TY, TW + 10.0f, TH + 6.0f);
		DrawText(Tip, FLinearColor(1.0f, 0.7f, 0.2f), TX + 5.0f, TY + 3.0f, Font, 1.0f);
	}
}

void ARtsMinimapHud::DrawPlacementGhost()
{
	ARtsBridgeGameMode* GM = GetWorld() ? GetWorld()->GetAuthGameMode<ARtsBridgeGameMode>() : nullptr;
	const ARtsRtsPlayerController* RPC = Cast<ARtsRtsPlayerController>(PlayerOwner);
	FString Building;
	FIntPoint Cell;
	if (!GM || !RPC || !Canvas || !RPC->GetPlacement(Building, Cell) || Cell == FIntPoint(INT32_MIN, INT32_MIN))
		return;
	ARtsBridgeGameMode::FPlaceAnswer A;
	if (!GM->QueryPlace(Building, Cell.X, Cell.Y, A))
		return;
	const float C = ARtsBridgeGameMode::CellUU;
	const FLinearColor Fill = A.bAllowed ? FLinearColor(0.2f, 1.0f, 0.3f, 0.28f) : FLinearColor(1.0f, 0.2f, 0.15f, 0.30f);
	const FLinearColor Edge = A.bAllowed ? FLinearColor(0.3f, 1.0f, 0.4f, 1.0f) : FLinearColor(1.0f, 0.3f, 0.25f, 1.0f);
	// One projected quad per cell (the camera is tilted, so cells are trapezoids): drawn as
	// the screen bounding box of each projected cell, which reads as a tinted footprint.
	for (int32 Y = A.Rect.Min.Y; Y < A.Rect.Max.Y; ++Y)
		for (int32 X = A.Rect.Min.X; X < A.Rect.Max.X; ++X)
		{
			const FVector S0 = Project(FVector(X * C + 4.0f, Y * C + 4.0f, 2.0f));
			const FVector S1 = Project(FVector((X + 1) * C - 4.0f, (Y + 1) * C - 4.0f, 2.0f));
			if (S0.Z <= 0.0 || S1.Z <= 0.0)
				continue;
			const FVector2D Mn(FMath::Min(S0.X, S1.X), FMath::Min(S0.Y, S1.Y));
			const FVector2D Mx(FMath::Max(S0.X, S1.X), FMath::Max(S0.Y, S1.Y));
			DrawRect(Fill, Mn.X, Mn.Y, Mx.X - Mn.X, Mx.Y - Mn.Y);
		}
	// Outline of the whole footprint, corner to corner on the ground.
	const FVector P[4] = {
		Project(FVector(A.Rect.Min.X * C, A.Rect.Min.Y * C, 2.0f)), Project(FVector(A.Rect.Max.X * C, A.Rect.Min.Y * C, 2.0f)),
		Project(FVector(A.Rect.Max.X * C, A.Rect.Max.Y * C, 2.0f)), Project(FVector(A.Rect.Min.X * C, A.Rect.Max.Y * C, 2.0f)) };
	bool bAllFront = true;
	for (const FVector& V : P)
		bAllFront &= V.Z > 0.0;
	if (bAllFront)
		for (int32 i = 0; i < 4; ++i)
			DrawLine(P[i].X, P[i].Y, P[(i + 1) % 4].X, P[(i + 1) % 4].Y, Edge, 2.0f);
	const FString Why = PlaceReasonText(A.Reason);
	float MX = 0.0f, MY = 0.0f;
	if (!Why.IsEmpty() && PlayerOwner && PlayerOwner->GetMousePosition(MX, MY))
	{
		UFont* Font = GEngine ? GEngine->GetMediumFont() : nullptr;
		float W = 0.0f, H = 0.0f;
		GetTextSize(Why, W, H, Font, 1.0f);
		DrawRect(FLinearColor(0.0f, 0.0f, 0.0f, 0.7f), MX + 16.0f, MY + 14.0f, W + 8.0f, H + 4.0f);
		DrawText(Why, FLinearColor(1.0f, 0.45f, 0.35f), MX + 20.0f, MY + 16.0f, Font, 1.0f);
	}
}

void ARtsMinimapHud::DrawConstructionBars()
{
	const ARtsBridgeGameMode* GM = GetWorld() ? GetWorld()->GetAuthGameMode<ARtsBridgeGameMode>() : nullptr;
	if (!GM)
		return;
	static constexpr float W = 50.0f, H = 5.0f, AboveUU = 140.0f;
	for (const ARtsSimUnitActor* U : GM->GetUnitActors())
	{
		if (!U || U->IsDying())
			continue;
		const FRtsUnitSnapshot* R = GM->GetUnitRow(U->GetSimUnitId());
		if (!R || !R->IsBuilding() || R->ConstructionRemaining <= 0 || R->ConstructionTotal <= 0)
			continue;
		FVector L = U->GetActorLocation();
		L.Z = AboveUU;
		const FVector S = Project(L);
		if (S.Z <= 0.0)
			continue;
		const float F = 1.0f - float(R->ConstructionRemaining) / float(R->ConstructionTotal);
		const float X = S.X - W * 0.5f, Y = S.Y - H * 0.5f;
		DrawRect(FLinearColor(0.0f, 0.0f, 0.0f, 0.75f), X - 1.0f, Y - 1.0f, W + 2.0f, H + 2.0f);
		DrawRect(FLinearColor(0.35f, 0.75f, 1.0f), X, Y, W * F, H);
	}
}

void ARtsMinimapHud::DrawChannelBars()
{
	// Mindbender: a purple line to what it is channelling on, a filling bar with the seconds
	// left over both ends, and a faint line to each unit it holds.
	const ARtsBridgeGameMode* GM = GetWorld() ? GetWorld()->GetAuthGameMode<ARtsBridgeGameMode>() : nullptr;
	if (!GM)
		return;
	TMap<int32, const ARtsSimUnitActor*> ById;
	for (const ARtsSimUnitActor* U : GM->GetUnitActors())
		if (U && !U->IsDying())
			ById.Add(U->GetSimUnitId(), U);
	static constexpr float W = 56.0f, H = 6.0f, AboveUU = 170.0f;
	const FLinearColor Purple(0.75f, 0.35f, 1.0f);
	auto Bar = [&](const ARtsSimUnitActor* A, float F, const FString& Label)
	{
		FVector L = A->GetActorLocation();
		L.Z += AboveUU;
		const FVector S = Project(L);
		if (S.Z <= 0.0)
			return;
		const float X = S.X - W * 0.5f, Y = S.Y - H * 0.5f;
		DrawRect(FLinearColor(0.0f, 0.0f, 0.0f, 0.75f), X - 1.0f, Y - 1.0f, W + 2.0f, H + 2.0f);
		DrawRect(Purple, X, Y, W * F, H);
		DrawCentredText(Label, GEngine->GetSmallFont(), S.X, Y - 14.0f, 1.0f, Purple);
	};
	for (const TPair<int32, const ARtsSimUnitActor*>& P : ById)
	{
		const FRtsUnitSnapshot* R = GM->GetUnitRow(P.Key);
		if (!R)
			continue;
		if (R->ControlledBy >= 0)
			if (const ARtsSimUnitActor* const* M = ById.Find(R->ControlledBy))
			{
				const FVector A = Project((*M)->GetActorLocation() + FVector(0, 0, 40.0));
				const FVector B = Project(P.Value->GetActorLocation() + FVector(0, 0, 40.0));
				if (A.Z > 0.0 && B.Z > 0.0)
					DrawLine(A.X, A.Y, B.X, B.Y, FLinearColor(0.75f, 0.35f, 1.0f, 0.35f), 1.0f);
			}
		if (R->ChannelTarget < 0 || R->ChannelNeed <= 0)
			continue;
		const float F = FMath::Clamp(float(R->Channel) / float(R->ChannelNeed), 0.0f, 1.0f);
		const FString Label = FString::Printf(TEXT("%.1fs"), (R->ChannelNeed - R->Channel) / 20.0f);
		Bar(P.Value, F, Label);
		if (const ARtsSimUnitActor* const* T = ById.Find(R->ChannelTarget))
		{
			Bar(*T, F, Label);
			const FVector A = Project(P.Value->GetActorLocation() + FVector(0, 0, 40.0));
			const FVector B = Project((*T)->GetActorLocation() + FVector(0, 0, 40.0));
			if (A.Z > 0.0 && B.Z > 0.0)
				DrawLine(A.X, A.Y, B.X, B.Y, Purple, 2.0f);
		}
	}
}

// ---- T37: production panel and rally points --------------------------------------------------

namespace
{
	constexpr int32 ProdCols = 4;
	constexpr float ProdBtnW = 104.0f, ProdBtnH = 44.0f, ProdGap = 4.0f, ProdPad = 8.0f, ProdHeader = 24.0f;
	constexpr float ProdSlotW = 80.0f, ProdSlotH = 30.0f, ProdBottom = 10.0f;
}

ARtsMinimapHud::FProductionLayout ARtsMinimapHud::ProductionLayout(const FVector2D& Vp, int32 NumUnits)
{
	FProductionLayout L;
	const int32 Rows = FMath::Max(1, (NumUnits + ProdCols - 1) / ProdCols);
	const float W = ProdPad * 2.0f + ProdCols * ProdBtnW + (ProdCols - 1) * ProdGap;
	const float H = ProdHeader + Rows * (ProdBtnH + ProdGap) + ProdSlotH + ProdPad * 2.0f;
	const FVector2D Min((Vp.X - W) * 0.5f, Vp.Y - ProdBottom - H);
	L.Panel = FBox2D(Min, Min + FVector2D(W, H));
	for (int32 i = 0; i < NumUnits; ++i)
	{
		const float X = Min.X + ProdPad + (i % ProdCols) * (ProdBtnW + ProdGap);
		const float Y = Min.Y + ProdHeader + (i / ProdCols) * (ProdBtnH + ProdGap);
		L.Units.Add(FBox2D(FVector2D(X, Y), FVector2D(X + ProdBtnW, Y + ProdBtnH)));
	}
	const float QY = Min.Y + ProdHeader + Rows * (ProdBtnH + ProdGap) + ProdPad * 0.5f;
	for (int32 i = 0; i < ProductionQueueSlots; ++i)
	{
		const float X = Min.X + ProdPad + i * (ProdSlotW + ProdGap);
		L.Queue.Add(FBox2D(FVector2D(X, QY), FVector2D(X + ProdSlotW, QY + ProdSlotH)));
	}
	return L;
}

ARtsMinimapHud::EProductionHit ARtsMinimapHud::ProductionHit(const FVector2D& Vp, int32 NumUnits, const FVector2D& Pos, int32& OutIndex)
{
	OutIndex = INDEX_NONE;
	const FProductionLayout L = ProductionLayout(Vp, NumUnits);
	if (!L.Panel.IsInside(Pos))
		return EProductionHit::None;
	for (int32 i = 0; i < L.Units.Num(); ++i)
		if (L.Units[i].IsInside(Pos))
		{
			OutIndex = i;
			return EProductionHit::Unit;
		}
	for (int32 i = 0; i < L.Queue.Num(); ++i)
		if (L.Queue[i].IsInside(Pos))
		{
			OutIndex = i;
			return EProductionHit::Queue;
		}
	return EProductionHit::Panel;
}

void ARtsMinimapHud::DrawProductionPanel()
{
	const ARtsBridgeGameMode* GM = GetWorld() ? GetWorld()->GetAuthGameMode<ARtsBridgeGameMode>() : nullptr;
	if (!GM || !Canvas || GM->IsMatchScreenUp())
		return;
	const int32 ProducerId = GM->GetSelectedProducer();
	const FRtsUnitSnapshot* B = ProducerId != INDEX_NONE ? GM->GetUnitRow(ProducerId) : nullptr;
	if (!B)
		return;
	const TArray<FRtsUnitType> Types = GM->TrainableAt(B->BuildingId);
	const FVector2D Vp(Canvas->SizeX, Canvas->SizeY);
	const FProductionLayout L = ProductionLayout(Vp, Types.Num());
	const FVector2D PS = L.Panel.GetSize();
	DrawRect(FLinearColor(0.03f, 0.04f, 0.06f, 0.85f), L.Panel.Min.X, L.Panel.Min.Y, PS.X, PS.Y);
	UFont* Font = GEngine ? GEngine->GetMediumFont() : nullptr;
	UFont* Small = GEngine ? GEngine->GetSmallFont() : nullptr;
	const FRtsBuildingType* BT = GM->FindBuildingType(B->BuildingId);
	const bool bBuilding = B->ConstructionRemaining > 0;
	const FString Title = (BT && !BT->Name.IsEmpty() ? BT->Name : B->BuildingId)
		+ (bBuilding ? TEXT("  (under construction)") : TEXT("  -  LMB train, Shift x5, RMB cancel"));
	DrawText(Title, FLinearColor(0.9f, 0.9f, 0.9f), L.Panel.Min.X + ProdPad, L.Panel.Min.Y + 4.0f, Small, 1.0f);

	const FRtsFactionSnapshot* F = GM->GetFactionState(ARtsBridgeGameMode::PlayerFaction);
	const int32 Credits = F ? F->Credits : 0;
	const bool bFull = B->ProductionQueue.Num() >= ProductionQueueSlots;
	float MX = -1.0f, MY = -1.0f;
	if (PlayerOwner)
		PlayerOwner->GetMousePosition(MX, MY);
	const FVector2D Mouse(MX, MY);
	FString HoverText; // the hovered unit's description, drawn above the panel
	for (int32 i = 0; i < Types.Num(); ++i)
	{
		const FRtsUnitType& U = Types[i];
		const FBox2D& R = L.Units[i];
		const FVector2D S = R.GetSize();
		const bool bOn = !bBuilding && !bFull && Credits >= U.Cost;
		const int32 Queued = B->ProductionQueue.FilterByPredicate([&U](const FString& Q) { return Q == U.Id; }).Num();
		FLinearColor Fill = bOn ? FLinearColor(0.14f, 0.17f, 0.22f, 0.95f) : FLinearColor(0.08f, 0.08f, 0.09f, 0.9f);
		if (bOn && R.IsInside(Mouse))
			Fill = FLinearColor(0.24f, 0.29f, 0.36f, 0.95f);
		DrawRect(Fill, R.Min.X, R.Min.Y, S.X, S.Y);
		const FLinearColor TextCol = bOn ? FLinearColor::White : FLinearColor(0.5f, 0.5f, 0.5f);
		DrawText(U.Name.IsEmpty() ? U.Id : U.Name, TextCol, R.Min.X + 4.0f, R.Min.Y + 3.0f, Small, 1.0f);
		DrawText(FString::Printf(TEXT("$%d"), U.Cost), Credits >= U.Cost ? FLinearColor(1.0f, 0.86f, 0.35f) : FLinearColor(1.0f, 0.4f, 0.3f),
			R.Min.X + 4.0f, R.Min.Y + 22.0f, Small, 1.0f);
		if (R.IsInside(Mouse) && !U.Description.IsEmpty())
			HoverText = FString::Printf(TEXT("%s: %s"), U.Name.IsEmpty() ? *U.Id : *U.Name, *U.Description);
		if (Queued > 0)
		{
			const FString QText = FString::Printf(TEXT("x%d"), Queued);
			float QW = 0.0f, QH = 0.0f;
			GetTextSize(QText, QW, QH, Font, 1.0f);
			DrawText(QText, FLinearColor(0.4f, 1.0f, 0.45f), R.Max.X - 4.0f - QW, R.Min.Y + 20.0f, Font, 1.0f);
		}
	}
	if (!HoverText.IsEmpty())
	{
		float HW = 0.0f, HH = 0.0f;
		GetTextSize(HoverText, HW, HH, Font, 1.0f);
		const float HX = L.Panel.Min.X, HY = L.Panel.Min.Y - HH - 10.0f;
		DrawRect(FLinearColor(0.0f, 0.0f, 0.0f, 0.8f), HX, HY, HW + 12.0f, HH + 6.0f);
		DrawText(HoverText, FLinearColor::White, HX + 6.0f, HY + 3.0f, Font, 1.0f);
	}
	for (int32 i = 0; i < L.Queue.Num(); ++i)
	{
		const FBox2D& R = L.Queue[i];
		const FVector2D S = R.GetSize();
		const bool bHas = B->ProductionQueue.IsValidIndex(i);
		DrawRect(bHas ? FLinearColor(0.12f, 0.2f, 0.14f, 0.95f) : FLinearColor(0.06f, 0.06f, 0.07f, 0.8f), R.Min.X, R.Min.Y, S.X, S.Y);
		if (!bHas)
			continue;
		const FRtsUnitType* QT = Types.FindByPredicate([&](const FRtsUnitType& U) { return U.Id == B->ProductionQueue[i]; });
		const FString Label = QT && !QT->Name.IsEmpty() ? QT->Name : B->ProductionQueue[i];
		DrawText(Label.Left(11), FLinearColor::White, R.Min.X + 3.0f, R.Min.Y + 2.0f, Small, 1.0f);
		if (i == 0 && B->QueueHeadTotal > 0)
		{
			const float P = 1.0f - float(B->QueueHeadRemaining) / float(B->QueueHeadTotal);
			DrawRect(FLinearColor(0.0f, 0.0f, 0.0f, 0.75f), R.Min.X + 2.0f, R.Max.Y - 7.0f, S.X - 4.0f, 5.0f);
			DrawRect(FLinearColor(0.35f, 0.75f, 1.0f), R.Min.X + 2.0f, R.Max.Y - 7.0f, (S.X - 4.0f) * P, 5.0f);
		}
	}
}

void ARtsMinimapHud::DrawRallyPoints()
{
	// A line from each selected own building to its rally point, and a flag post there.
	const ARtsBridgeGameMode* GM = GetWorld() ? GetWorld()->GetAuthGameMode<ARtsBridgeGameMode>() : nullptr;
	if (!GM)
		return;
	const float C = ARtsBridgeGameMode::CellUU;
	const FLinearColor Col(1.0f, 0.85f, 0.25f, 0.9f);
	for (const int32 Id : GM->GetSelectedIds())
	{
		const FRtsUnitSnapshot* R = GM->GetUnitRow(Id);
		if (!R || !R->bHasRally || R->Faction != ARtsBridgeGameMode::PlayerFaction)
			continue;
		const FVector From = Project(FVector(R->X * C, R->Y * C, 5.0f));
		const FVector To = Project(FVector(R->RallyX * C, R->RallyY * C, 5.0f));
		const FVector Top = Project(FVector(R->RallyX * C, R->RallyY * C, 120.0f));
		if (From.Z <= 0.0 || To.Z <= 0.0 || Top.Z <= 0.0)
			continue;
		DrawLine(From.X, From.Y, To.X, To.Y, FLinearColor(Col.R, Col.G, Col.B, 0.5f), 1.5f);
		DrawLine(To.X, To.Y, Top.X, Top.Y, Col, 2.0f);
		DrawRect(Col, Top.X, Top.Y, 14.0f, 9.0f);
	}
}

// ---- fog of war, ability bar, superweapon telegraphs, rig control -----------------------------

namespace
{
	constexpr float FogUnexploredA = 0.86f, FogExploredA = 0.5f;
	constexpr float AbilityBtnW = 118.0f, AbilityBtnH = 34.0f, AbilityGap = 4.0f, AbilityBottom = 10.0f;

	float FogAlpha(uint8 F) { return F == 2 ? 0.0f : F == 1 ? FogExploredA : FogUnexploredA; }
}

void ARtsMinimapHud::DrawFog()
{
	const ARtsBridgeGameMode* GM = GetWorld() ? GetWorld()->GetAuthGameMode<ARtsBridgeGameMode>() : nullptr;
	if (!GM || !PlayerOwner || !GM->IsFogEnabled() || GM->GetFogW() == 0)
		return;
	// the part of the map the camera sees: the viewport corners on the ground
	const FVector2D Vp(Canvas->SizeX, Canvas->SizeY);
	const FVector2D Corners[4] = { {0, 0}, {Vp.X, 0}, {Vp.X, Vp.Y}, {0, Vp.Y} };
	FBox2D View(ForceInit);
	for (const FVector2D& C : Corners)
	{
		FVector O, D;
		if (!PlayerOwner->DeprojectScreenPositionToWorld(C.X, C.Y, O, D))
			return;
		const double T = (D.Z < -1e-3) ? FMath::Min(-O.Z / D.Z, 50000.0) : 50000.0;
		View += FVector2D(O + D * T);
	}
	const float CellW = ARtsBridgeGameMode::FogCell * ARtsBridgeGameMode::CellUU;
	const int32 FW = GM->GetFogW(), FH = GM->GetFogH();
	const int32 X0 = FMath::Clamp(FMath::FloorToInt(View.Min.X / CellW) - 1, 0, FW - 1);
	const int32 X1 = FMath::Clamp(FMath::FloorToInt(View.Max.X / CellW) + 1, 0, FW - 1);
	const int32 Y0 = FMath::Clamp(FMath::FloorToInt(View.Min.Y / CellW) - 1, 0, FH - 1);
	const int32 Y1 = FMath::Clamp(FMath::FloorToInt(View.Max.Y / CellW) + 1, 0, FH - 1);
	// vertices on the cell corners; each takes the mean darkness of the four cells around it,
	// so the edge of sight is a soft gradient rather than stair steps
	const int32 VW = X1 - X0 + 2, VH = Y1 - Y0 + 2;
	TArray<FVector2D> Pos;
	TArray<float> Alpha;
	TArray<bool> Ok;
	Pos.SetNumUninitialized(VW * VH);
	Alpha.SetNumUninitialized(VW * VH);
	Ok.SetNumUninitialized(VW * VH);
	for (int32 Vy = 0; Vy < VH; ++Vy)
		for (int32 Vx = 0; Vx < VW; ++Vx)
		{
			const int32 Gx = X0 + Vx, Gy = Y0 + Vy; // vertex at the top-left corner of cell (Gx, Gy)
			const float A = (FogAlpha(GM->FogAt(Gx - 1, Gy - 1)) + FogAlpha(GM->FogAt(Gx, Gy - 1))
				+ FogAlpha(GM->FogAt(Gx - 1, Gy)) + FogAlpha(GM->FogAt(Gx, Gy))) * 0.25f;
			const int32 I = Vy * VW + Vx;
			Alpha[I] = A;
			const FVector S = Project(FVector(Gx * CellW, Gy * CellW, 30.0));
			Ok[I] = S.Z > 0.0;
			Pos[I] = FVector2D(S.X, S.Y);
		}
	TArray<FCanvasUVTri> Tris;
	Tris.Reserve((VW - 1) * (VH - 1) * 2);
	auto Tri = [&](int32 A, int32 B, int32 C)
	{
		FCanvasUVTri T;
		T.V0_Pos = Pos[A]; T.V1_Pos = Pos[B]; T.V2_Pos = Pos[C];
		T.V0_Color = FLinearColor(0.0f, 0.0f, 0.02f, Alpha[A]);
		T.V1_Color = FLinearColor(0.0f, 0.0f, 0.02f, Alpha[B]);
		T.V2_Color = FLinearColor(0.0f, 0.0f, 0.02f, Alpha[C]);
		Tris.Add(T);
	};
	for (int32 Vy = 0; Vy + 1 < VH; ++Vy)
		for (int32 Vx = 0; Vx + 1 < VW; ++Vx)
		{
			const int32 A = Vy * VW + Vx, B = A + 1, C = A + VW, D = C + 1;
			if (!Ok[A] || !Ok[B] || !Ok[C] || !Ok[D])
				continue;
			if (Alpha[A] <= 0.0f && Alpha[B] <= 0.0f && Alpha[C] <= 0.0f && Alpha[D] <= 0.0f)
				continue;
			Tri(A, B, D);
			Tri(A, D, C);
		}
	if (Tris.Num() == 0)
		return;
	FCanvasTriangleItem Item(Tris, GWhiteTexture);
	Item.BlendMode = SE_BLEND_Translucent;
	Canvas->DrawItem(Item);
}

void ARtsMinimapHud::DrawMinimapFog(const FBox2D& R)
{
	const ARtsBridgeGameMode* GM = GetWorld() ? GetWorld()->GetAuthGameMode<ARtsBridgeGameMode>() : nullptr;
	if (!GM || !GM->IsFogEnabled() || GM->GetFogW() == 0)
		return;
	const int32 FW = GM->GetFogW(), FH = GM->GetFogH();
	const FVector2D Sz = R.GetSize();
	const float Cw = Sz.X / FW, Ch = Sz.Y / FH;
	for (int32 Y = 0; Y < FH; ++Y)
	{
		int32 X = 0;
		while (X < FW)
		{
			const uint8 F = GM->FogAt(X, Y);
			int32 End = X + 1;
			while (End < FW && GM->FogAt(End, Y) == F)
				++End;
			if (F != 2)
				DrawRect(FLinearColor(0.0f, 0.0f, 0.02f, FogAlpha(F)), R.Min.X + X * Cw, R.Min.Y + Y * Ch, (End - X) * Cw, Ch + 0.5f);
			X = End;
		}
	}
}

TArray<ARtsMinimapHud::FAbilityButton> ARtsMinimapHud::AbilityButtons(ARtsBridgeGameMode& GM)
{
	TArray<FAbilityButton> B;
	const ARtsBridgeGameMode::FSelectionAbilities A = GM.GetSelectionAbilities();
	int32 PhaseWait = 0, ChargeLeft = TNumericLimits<int32>::Max(), Used = 0, Cap = 0;
	bool bSwBuilding = false;
	for (const int32 Id : GM.GetSelectedIds())
		if (const FRtsUnitSnapshot* R = GM.GetUnitRow(Id))
		{
			if (R->Faction != ARtsBridgeGameMode::PlayerFaction)
				continue;
			if (R->PhaseTicks >= 0 && R->PhaseCooldown > 0)
				PhaseWait = FMath::Max(PhaseWait, R->PhaseCooldown);
			if (R->IsSuperweapon() && R->ConstructionRemaining > 0)
				bSwBuilding = true;
			else if (R->IsSuperweapon() && !R->bStrike)
				ChargeLeft = FMath::Min(ChargeLeft, R->Charge);
			if (!R->Holds.IsEmpty())
			{
				Used += R->Used;
				Cap += R->Capacity;
			}
		}
	if (A.Phase > 0)
		B.Add({ EAbility::Phase, A.PhaseReady > 0 ? FString(TEXT("Phase  (Q)")) : FString::Printf(TEXT("Phase  %.0fs"), PhaseWait / 20.0f), A.PhaseReady > 0 });
	if (A.Conscript > 0)
		B.Add({ EAbility::Conscript, TEXT("Conscript  (C)"), true });
	if (Cap > 0)
		B.Add({ EAbility::Unload, FString::Printf(TEXT("Unload %d/%d (U)"), Used, Cap), A.Unload > 0 });
	if (A.Teleport > 0)
		B.Add({ EAbility::Teleport, TEXT("Teleport  (T)"), true });
	if (A.Fire > 0)
	{
		const FRtsFactionSnapshot* F = GM.GetFactionState(ARtsBridgeGameMode::PlayerFaction);
		const bool bLowPower = F && F->PowerDraw > F->PowerSupply;
		B.Add({ EAbility::Fire, A.FireReady > 0 ? FString(TEXT("FIRE  (G)"))
			: ChargeLeft != TNumericLimits<int32>::Max() ? FString::Printf(TEXT("Charging %d:%02d%s"), ChargeLeft / 20 / 60, (ChargeLeft / 20) % 60, bLowPower ? TEXT(" (no power)") : TEXT(""))
			: bSwBuilding ? FString(TEXT("Building...")) : FString(TEXT("Striking...")),
			A.FireReady > 0 });
	}
	if (A.Deploy > 0)
		B.Add({ EAbility::Deploy, TEXT("Deploy  (E)"), true });
	return B;
}

TArray<FBox2D> ARtsMinimapHud::AbilityLayout(ARtsBridgeGameMode& GM, const FVector2D& Vp, int32 N)
{
	TArray<FBox2D> Out;
	if (N <= 0)
		return Out;
	float Bottom = Vp.Y - AbilityBottom;
	const int32 Producer = GM.GetSelectedProducer();
	if (const FRtsUnitSnapshot* B = Producer != INDEX_NONE ? GM.GetUnitRow(Producer) : nullptr)
		Bottom = ProductionLayout(Vp, GM.TrainableAt(B->BuildingId).Num()).Panel.Min.Y - 8.0f;
	const float W = N * AbilityBtnW + (N - 1) * AbilityGap;
	float X = (Vp.X - W) * 0.5f;
	for (int32 i = 0; i < N; ++i, X += AbilityBtnW + AbilityGap)
		Out.Add(FBox2D(FVector2D(X, Bottom - AbilityBtnH), FVector2D(X + AbilityBtnW, Bottom)));
	return Out;
}

int32 ARtsMinimapHud::AbilityHit(ARtsBridgeGameMode& GM, const FVector2D& Vp, const FVector2D& Pos)
{
	const TArray<FBox2D> L = AbilityLayout(GM, Vp, AbilityButtons(GM).Num());
	for (int32 i = 0; i < L.Num(); ++i)
		if (L[i].IsInside(Pos))
			return i;
	return INDEX_NONE;
}

void ARtsMinimapHud::DrawAbilityBar()
{
	ARtsBridgeGameMode* GM = GetWorld() ? GetWorld()->GetAuthGameMode<ARtsBridgeGameMode>() : nullptr;
	if (!GM || GM->IsMatchScreenUp())
		return;
	const FVector2D Vp(Canvas->SizeX, Canvas->SizeY);
	const TArray<FAbilityButton> Buttons = AbilityButtons(*GM);
	const TArray<FBox2D> L = AbilityLayout(*GM, Vp, Buttons.Num());
	float MX = -1.0f, MY = -1.0f;
	if (PlayerOwner)
		PlayerOwner->GetMousePosition(MX, MY);
	for (int32 i = 0; i < Buttons.Num(); ++i)
		DrawButton(L[i], Buttons[i].Label, Buttons[i].bEnabled && L[i].IsInside(FVector2D(MX, MY)), Buttons[i].bEnabled ? 1.0f : 0.45f);
	// what a pending click will do
	if (const ARtsRtsPlayerController* RPC = Cast<ARtsRtsPlayerController>(PlayerOwner))
		if (RPC->GetTargeting() != ARtsRtsPlayerController::ETargeting::None)
		{
			const bool bFire = RPC->GetTargeting() == ARtsRtsPlayerController::ETargeting::Fire;
			const float Y = L.Num() > 0 ? L[0].Min.Y - 24.0f : Vp.Y - 60.0f;
			DrawCentredText(bFire ? TEXT("Click the strike target  (right-click cancels)") : TEXT("Click a Teleport Node to send them there  (right-click cancels)"),
				GEngine->GetMediumFont(), Vp.X * 0.5f, Y, 1.0f, bFire ? FLinearColor(1.0f, 0.35f, 0.25f) : FLinearColor(0.5f, 0.8f, 1.0f));
			if (bFire && MX >= 0.0f)
			{
				// the blast radius under the cursor
				float Radius = 0.0f;
				for (const int32 Id : GM->GetSelectedIds())
					if (const FRtsUnitSnapshot* R = GM->GetUnitRow(Id))
						if (R->IsSuperweapon())
							Radius = FMath::Max(Radius, float(R->StrikeRadius));
				FVector O, D;
				if (Radius > 0.0f && PlayerOwner->DeprojectScreenPositionToWorld(MX, MY, O, D) && D.Z < -1e-3)
				{
					const FVector P = O + D * (-O.Z / D.Z);
					DrawGroundCircle(FVector2D(P.X, P.Y), Radius * ARtsBridgeGameMode::CellUU, FLinearColor(1.0f, 0.35f, 0.25f, 0.8f), 2.0f);
				}
			}
		}
}

void ARtsMinimapHud::DrawStrikes()
{
	// a superweapon strike on its way: a pulsing red ring on the target and the seconds left,
	// for everyone (the warning is the point)
	const ARtsBridgeGameMode* GM = GetWorld() ? GetWorld()->GetAuthGameMode<ARtsBridgeGameMode>() : nullptr;
	if (!GM)
		return;
	const double Now = GetWorld()->GetRealTimeSeconds();
	const float Pulse = 0.55f + 0.45f * FMath::Sin(float(Now) * 10.0f);
	for (const TPair<int32, FRtsUnitSnapshot>& P : GM->GetUnitRows())
	{
		const FRtsUnitSnapshot& R = P.Value;
		if (!R.bStrike)
			continue;
		const FVector2D C(R.StrikeX * ARtsBridgeGameMode::CellUU, R.StrikeY * ARtsBridgeGameMode::CellUU);
		const float Rad = float(FMath::Max(1.0, R.StrikeRadius)) * ARtsBridgeGameMode::CellUU;
		const FLinearColor Red(1.0f, 0.15f, 0.1f, Pulse);
		DrawGroundCircle(C, Rad, Red, 3.0f);
		DrawGroundCircle(C, Rad * 0.6f, FLinearColor(1.0f, 0.15f, 0.1f, Pulse * 0.6f), 2.0f);
		DrawGroundCircle(C, Rad * 0.15f, Red, 2.0f);
		const FVector S = Project(FVector(C.X, C.Y, 60.0));
		if (S.Z > 0.0)
			DrawCentredText(FString::Printf(TEXT("STRIKE %.1fs"), R.StrikeIn / 20.0f), GEngine->GetMediumFont(), S.X, S.Y - 10.0f, 1.0f,
				FLinearColor(1.0f, 0.3f, 0.2f));
	}
}

void ARtsMinimapHud::DrawRigBars()
{
	// hold-to-capture rigs: their state, and a bar in the taking side's colour while it is held;
	// own cloaked units get a faint blue ring (enemies without a detector can't see them)
	const ARtsBridgeGameMode* GM = GetWorld() ? GetWorld()->GetAuthGameMode<ARtsBridgeGameMode>() : nullptr;
	if (!GM)
		return;
	static constexpr float W = 70.0f, H = 6.0f, AboveUU = 220.0f;
	for (const ARtsSimUnitActor* A : GM->GetUnitActors())
	{
		if (!A || A->IsDying())
			continue;
		const FRtsUnitSnapshot* R = GM->GetUnitRow(A->GetSimUnitId());
		if (!R)
			continue;
		if (R->bCloaked && R->Faction == ARtsBridgeGameMode::PlayerFaction)
			DrawGroundCircle(FVector2D(A->GetActorLocation()), 45.0f, FLinearColor(0.5f, 0.75f, 1.0f, 0.55f), 1.5f);
		if (R->Control.IsEmpty())
			continue;
		FVector L = A->GetActorLocation();
		L.Z += AboveUU;
		const FVector S = Project(L);
		if (S.Z <= 0.0)
			continue;
		const float X = S.X - W * 0.5f, Y = S.Y - H * 0.5f;
		const bool bTaking = R->Hold > 0 && R->HoldNeed > 0;
		const FLinearColor Col = bTaking ? ARtsSimUnitActor::FactionColor(R->HoldFaction) : FLinearColor(0.8f, 0.8f, 0.8f);
		if (bTaking)
		{
			DrawRect(FLinearColor(0.0f, 0.0f, 0.0f, 0.75f), X - 1.0f, Y - 1.0f, W + 2.0f, H + 2.0f);
			DrawRect(Col, X, Y, W * FMath::Clamp(float(R->Hold) / float(R->HoldNeed), 0.0f, 1.0f), H);
		}
		DrawCentredText(R->Control.ToUpper(), GEngine->GetSmallFont(), S.X, Y - 14.0f, 1.0f, Col);
	}
}

// ---- T40: squad panel (stance, formation shape and spacing, vehicles/infantry order) --------

namespace
{
	constexpr float SquadBtnW = 74.0f, SquadBtnH = 24.0f, SquadGap = 3.0f, SquadRowGap = 20.0f;
}

FString ARtsMinimapHud::SquadRowTitle(ESquadKind Kind)
{
	switch (Kind)
	{
	case ESquadKind::Stance: return TEXT("Stance");
	case ESquadKind::Order: return TEXT("In front");
	default: return TEXT("Formation");
	}
}

TArray<ARtsMinimapHud::FSquadButton> ARtsMinimapHud::SquadButtons(int32 Mobile, int32 Infantry, int32 Vehicles, const FString& Stance,
	const FString& Order, const FString& Shape, bool bLoose, const FVector2D& Vp)
{
	TArray<FSquadButton> B;
	if (Mobile <= 0)
		return B;
	auto Add = [&B](ESquadKind K, const TCHAR* V, const TCHAR* L, bool bOn, int32 Row) { B.Add({ K, V, L, bOn, Row, FBox2D(ForceInit) }); };
	int32 Row = 0;
	Add(ESquadKind::Stance, TEXT("guard"), TEXT("Guard"), Stance == TEXT("guard"), Row);
	Add(ESquadKind::Stance, TEXT("pursue"), TEXT("Pursue"), Stance == TEXT("pursue"), Row);
	Add(ESquadKind::Stance, TEXT("flee"), TEXT("Flee"), Stance == TEXT("flee"), Row);
	if (Mobile >= 2)
	{
		++Row;
		static const TCHAR* Shapes[][2] = { { TEXT("none"), TEXT("None") }, { TEXT("line"), TEXT("Line") }, { TEXT("column"), TEXT("Column") },
			{ TEXT("wedge"), TEXT("Wedge") }, { TEXT("box"), TEXT("Box") } };
		for (const auto& S : Shapes)
			Add(ESquadKind::Shape, S[0], S[1], Shape == S[0], Row);
		Add(ESquadKind::Spacing, bLoose ? TEXT("tight") : TEXT("loose"), bLoose ? TEXT("Loose") : TEXT("Tight"), false, Row);
	}
	if (Infantry > 0 && Vehicles > 0)
	{
		++Row;
		Add(ESquadKind::Order, TEXT("none"), TEXT("Either"), Order == TEXT("none"), Row);
		Add(ESquadKind::Order, TEXT("vehicles-front"), TEXT("Vehicles"), Order == TEXT("vehicles-front"), Row);
		Add(ESquadKind::Order, TEXT("infantry-front"), TEXT("Infantry"), Order == TEXT("infantry-front"), Row);
	}
	// bottom row sits just above the minimap; each row has its title above it
	const float Base = MinimapRect(Vp).Min.Y - 10.0f;
	TArray<int32> Col;
	Col.Init(0, Row + 1);
	for (FSquadButton& Btn : B)
	{
		const float Y1 = Base - Btn.Row * (SquadBtnH + SquadRowGap);
		const float X0 = 14.0f + Col[Btn.Row]++ * (SquadBtnW + SquadGap);
		Btn.Box = FBox2D(FVector2D(X0, Y1 - SquadBtnH), FVector2D(X0 + SquadBtnW, Y1));
	}
	return B;
}

TArray<ARtsMinimapHud::FSquadButton> ARtsMinimapHud::SquadButtons(ARtsBridgeGameMode& GM, const FVector2D& Vp)
{
	if (GM.IsMatchScreenUp())
		return {};
	const ARtsBridgeGameMode::FSquadInfo Q = GM.GetSquadInfo();
	return SquadButtons(Q.Mobile, Q.Infantry, Q.Vehicles, Q.Stance, GM.FormationOrder, GM.FormationShape, GM.bFormationLoose, Vp);
}

int32 ARtsMinimapHud::SquadHit(ARtsBridgeGameMode& GM, const FVector2D& Vp, const FVector2D& Pos)
{
	const TArray<FSquadButton> B = SquadButtons(GM, Vp);
	for (int32 i = 0; i < B.Num(); ++i)
		if (B[i].Box.IsInside(Pos))
			return i;
	return INDEX_NONE;
}

void ARtsMinimapHud::DrawSquadPanel()
{
	ARtsBridgeGameMode* GM = GetWorld() ? GetWorld()->GetAuthGameMode<ARtsBridgeGameMode>() : nullptr;
	if (!GM)
		return;
	const FVector2D Vp(Canvas->SizeX, Canvas->SizeY);
	const TArray<FSquadButton> B = SquadButtons(*GM, Vp);
	float MX = -1.0f, MY = -1.0f;
	if (PlayerOwner)
		PlayerOwner->GetMousePosition(MX, MY);
	UFont* Small = GEngine ? GEngine->GetSmallFont() : nullptr;
	int32 TitledRow = -1;
	for (const FSquadButton& Btn : B)
	{
		if (Btn.Row != TitledRow)
		{
			TitledRow = Btn.Row;
			DrawText(SquadRowTitle(Btn.Kind), FLinearColor(0.8f, 0.85f, 0.9f, 0.9f), Btn.Box.Min.X, Btn.Box.Min.Y - 15.0f, Small, 1.0f);
		}
		DrawButton(Btn.Box, Btn.Label, Btn.bActive || Btn.Box.IsInside(FVector2D(MX, MY)), 1.0f);
		if (Btn.bActive)
			DrawRect(FLinearColor(0.35f, 0.9f, 0.45f, 1.0f), Btn.Box.Min.X + 3.0f, Btn.Box.Max.Y - 4.0f, Btn.Box.GetSize().X - 6.0f, 2.0f);
	}
}
