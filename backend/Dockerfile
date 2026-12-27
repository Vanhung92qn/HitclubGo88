# syntax=docker/dockerfile:1
# One build stage restores and publishes every host; each runtime stage carries exactly one host.
# Runtime base: Ubuntu "chiseled-extra" — no shell, non-root by default, ICU + tzdata included.
# (The business calendar refuses to start without time zone data, so a wrong base image fails loudly.)

ARG DOTNET_TAG=10.0

FROM mcr.microsoft.com/dotnet/sdk:${DOTNET_TAG} AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/Platform.Core/Platform.Core.csproj src/Platform.Core/
COPY src/Games.TaiXiu/Games.TaiXiu.csproj src/Games.TaiXiu/
COPY src/Games.TienLen/Games.TienLen.csproj src/Games.TienLen/
COPY src/Games.Sicbo/Games.Sicbo.csproj src/Games.Sicbo/
COPY src/Games.BauCua/Games.BauCua.csproj src/Games.BauCua/
COPY src/Games.XocDia/Games.XocDia.csproj src/Games.XocDia/
COPY src/Games.SamLoc/Games.SamLoc.csproj src/Games.SamLoc/
COPY src/Games.MauBinh/Games.MauBinh.csproj src/Games.MauBinh/
COPY src/Games.Lieng/Games.Lieng.csproj src/Games.Lieng/
COPY src/Games.Phom/Games.Phom.csproj src/Games.Phom/
COPY src/Games.RongHo/Games.RongHo.csproj src/Games.RongHo/
COPY src/Games.Aviator/Games.Aviator.csproj src/Games.Aviator/
COPY src/Games.LoDe/Games.LoDe.csproj src/Games.LoDe/
COPY src/Games.Baccarat/Games.Baccarat.csproj src/Games.Baccarat/
COPY src/Games.Roulette/Games.Roulette.csproj src/Games.Roulette/
COPY src/Games.Poker/Games.Poker.csproj src/Games.Poker/
COPY src/Games.XiTo/Games.XiTo.csproj src/Games.XiTo/
COPY src/Games.Slots/Games.Slots.csproj src/Games.Slots/
COPY src/Games.TrenDuoi/Games.TrenDuoi.csproj src/Games.TrenDuoi/
COPY src/Games.Keno/Games.Keno.csproj src/Games.Keno/
COPY src/Games.XiDach/Games.XiDach.csproj src/Games.XiDach/
COPY src/Games.BanCa/Games.BanCa.csproj src/Games.BanCa/
COPY src/Games.Volta/Games.Volta.csproj src/Games.Volta/
COPY src/Games.Catte/Games.Catte.csproj src/Games.Catte/
COPY src/Games.BatMon/Games.BatMon.csproj src/Games.BatMon/
COPY src/Games.CaoRua/Games.CaoRua.csproj src/Games.CaoRua/
COPY src/Games.TamHoa/Games.TamHoa.csproj src/Games.TamHoa/
COPY src/Games.HacHong/Games.HacHong.csproj src/Games.HacHong/
COPY src/Games.NumberGame/Games.NumberGame.csproj src/Games.NumberGame/
COPY src/Games.RussianRoulette/Games.RussianRoulette.csproj src/Games.RussianRoulette/
COPY src/Games.LongTu/Games.LongTu.csproj src/Games.LongTu/
COPY src/Games.Plinko/Games.Plinko.csproj src/Games.Plinko/
COPY src/Games.DaoVang/Games.DaoVang.csproj src/Games.DaoVang/
COPY src/Platform.Infrastructure/Platform.Infrastructure.csproj src/Platform.Infrastructure/
COPY src/Platform.Protocol/Platform.Protocol.csproj src/Platform.Protocol/
COPY src/Platform.Api/Platform.Api.csproj src/Platform.Api/
COPY src/Platform.GameHost/Platform.GameHost.csproj src/Platform.GameHost/
COPY src/Platform.Worker/Platform.Worker.csproj src/Platform.Worker/
COPY src/Platform.Migrator/Platform.Migrator.csproj src/Platform.Migrator/
COPY src/Platform.Admin/Platform.Admin.csproj src/Platform.Admin/
RUN dotnet restore src/Platform.Api/Platform.Api.csproj \
 && dotnet restore src/Platform.GameHost/Platform.GameHost.csproj \
 && dotnet restore src/Platform.Worker/Platform.Worker.csproj \
 && dotnet restore src/Platform.Migrator/Platform.Migrator.csproj \
 && dotnet restore src/Platform.Admin/Platform.Admin.csproj
COPY src/ src/
RUN dotnet publish src/Platform.Api/Platform.Api.csproj -c Release --no-restore -o /out/api \
 && dotnet publish src/Platform.GameHost/Platform.GameHost.csproj -c Release --no-restore -o /out/gamehost \
 && dotnet publish src/Platform.Worker/Platform.Worker.csproj -c Release --no-restore -o /out/worker \
 && dotnet publish src/Platform.Migrator/Platform.Migrator.csproj -c Release --no-restore -o /out/migrator \
 && dotnet publish src/Platform.Admin/Platform.Admin.csproj -c Release --no-restore -o /out/admin

FROM mcr.microsoft.com/dotnet/aspnet:${DOTNET_TAG}-noble-chiseled-extra AS runtime
# The commit this image was built from. deploy/scripts/verify-revision.sh refuses a deploy whose running
# containers carry any other revision; /health/version exposes it to checks from outside the VPS.
ARG GIT_SHA=unknown
LABEL org.opencontainers.image.revision=${GIT_SHA}
ENV PLATFORM_REVISION=${GIT_SHA}
WORKDIR /app

FROM runtime AS api
COPY --from=build /out/api .
ENTRYPOINT ["dotnet", "Platform.Api.dll"]

# The admin SPA (backend/src/Platform.Admin/web): built by Node, then copied into the admin image's wwwroot. Its own
# build stage, so the build of the other images never runs Node, and a change to the SPA rebuilds only the admin image
# (its tag follows src/Platform.Admin).
FROM node:24-slim AS admin-web
WORKDIR /web
COPY src/Platform.Admin/web/package.json src/Platform.Admin/web/package-lock.json ./
RUN npm ci
COPY src/Platform.Admin/web/ ./
RUN npm run build

# The admin API (P8): its own host, cookie + TOTP auth (Phase 1), serving the SPA from wwwroot and the API on the same
# origin, at admin.{$PLATFORM_SITE_HOST} behind Caddy.
FROM runtime AS admin
COPY --from=build /out/admin .
COPY --from=admin-web /web/dist ./wwwroot
ENTRYPOINT ["dotnet", "Platform.Admin.dll"]

FROM runtime AS gamehost
COPY --from=build /out/gamehost .
ENTRYPOINT ["dotnet", "Platform.GameHost.dll"]

FROM runtime AS worker
# The one-shot commands this worker has (src/Platform.Worker/Program.cs), space-separated. The end-to-end harness asks a
# worker only for a command its image lists (e2e/run.sh: worker_has) — an image without the label lists none, and an
# older worker took any word it did not know for "start the worker". tools/test_worker_commands.py holds it to the code.
LABEL platform.worker.commands="e2e-transfer reconcile reconcile-catch-up e2e-mark-test-account game-switch game-status tables-switch tables-list tables-void live-fake-round live-void tables-collect-rake create-account create-bots rename-bots create-crowd create-crowd-pools crowd-settings bot-report outbox-prune ledger-compact data-retention host-report lobby-mail lobby-news jackpot-pop jackpot-status promo-budget-fund"
COPY --from=build /out/worker .
ENTRYPOINT ["dotnet", "Platform.Worker.dll"]

FROM runtime AS migrator
COPY --from=build /out/migrator .
ENTRYPOINT ["dotnet", "Platform.Migrator.dll"]

# The staging stack's load generator (deploy/compose.staging.yml, profile "load"). Its own build stage: building the
# production images never compiles it, and a change to it never touches them.
FROM build AS loadgen-build
RUN dotnet publish src/Platform.LoadGen/Platform.LoadGen.csproj -c Release -o /out/loadgen

FROM runtime AS loadgen
COPY --from=loadgen-build /out/loadgen .
ENTRYPOINT ["dotnet", "Platform.LoadGen.dll"]
