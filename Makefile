.PHONY: test check run scenario godot-test gen fmt host-test host-publish export export-linux export-windows

DOTNET_HOME := $(HOME)/.dotnet
ifneq ($(wildcard $(DOTNET_HOME)/dotnet),)
export DOTNET_ROOT := $(DOTNET_HOME)
export PATH := $(DOTNET_HOME):$(PATH)
DOTNET := $(DOTNET_HOME)/dotnet
else
DOTNET := dotnet
endif

.PHONY: asset-build asset-install asset-sync

test:
	$(DOTNET) test sim/tests/Sim.Tests.csproj --nologo

check:
	_scripts/check.sh

gen:
	_scripts/gen-indexes.sh

fmt:
	$(DOTNET) format RTS.sln

asset-build:
	@test -n "$(ASSET_ID)" || (echo "Set ASSET_ID, e.g. make asset-build ASSET_ID=rifleman" >&2; exit 2)
	art/build-asset.sh "$(ASSET_ID)"

asset-install:
	@test -n "$(ASSET_ID)" || (echo "Set ASSET_ID, e.g. make asset-install ASSET_ID=rifleman" >&2; exit 2)
	art/build-asset.sh "$(ASSET_ID)" --install

asset-sync:
	@art/sync-assets.sh

scenario:
	$(DOTNET) run --project tools/scenario/Scenario.csproj -- $(S)

host-test:
	$(DOTNET) test tools/sim-host.tests/SimHost.Tests.csproj --nologo

host-publish:
	$(DOTNET) publish tools/sim-host/SimHost.csproj -c Release -r linux-x64 --self-contained true -p:PublishSingleFile=true -o dist/sim-host-linux-x64
	$(DOTNET) publish tools/sim-host/SimHost.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o dist/sim-host-win-x64

run:
	godot --path game

godot-test:
	godot --path game --headless --import --quit
	godot --path game --headless --quit
	godot --path game --headless -- --smoke | grep -q "SMOKE PASS"
	godot --path game --headless res://render/model-coverage.tscn | grep -q "MODEL_COVERAGE PASS"

# Release exports need 4.7.2.stable.mono templates and Drive-synced .glb assets first:
#   rclone copy "gdrive:RTS Assets/game/assets" game/assets/
# (docs/asset-storage.md — binaries live in Google Drive, not git)
# content/ sits outside the game/ project, so it is never packed into the pck.
# The exported binary chdirs to its own directory; ship content/ next to each
# executable so ScenarioLoader's documented fallback finds scenarios, maps and catalogs.
export: export-linux export-windows

export-linux:
	mkdir -p build/rts-linux
	godot --path game --headless --export-release "Linux" ../build/rts-linux/rts.x86_64
	rm -rf build/rts-linux/content
	cp -r content build/rts-linux/content

export-windows:
	mkdir -p build/rts-windows
	godot --path game --headless --export-release "Windows" ../build/rts-windows/rts.exe
	rm -rf build/rts-windows/content
	cp -r content build/rts-windows/content
