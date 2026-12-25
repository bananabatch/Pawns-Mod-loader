// SPDX-License-Identifier: MPL-2.0
using Pawns.Android.Builder;
using Pawns.Android.Phone;

namespace Pawns.Android.Patcher;

/// <summary>The only place that knows the classes behind the two interfaces. The window itself also runs with pretend ones.</summary>
static class Parts
{
    public static IAppBuilder Builder() => new AppBuilder();

    /// <param name="tools">Where adb goes.</param>
    public static IPhoneLink Phone(string tools) => new PhoneLink(tools);
}
