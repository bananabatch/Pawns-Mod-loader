// SPDX-License-Identifier: MPL-2.0
namespace Pawns.Manager.Services;

static class Host
{
    public static void Init() => Pawns.Install.Injector.IsGameRunning = () => Game.IsUpdating || (Shell.Game?.IsRunning ?? Game.RunningDir() != null);
}
