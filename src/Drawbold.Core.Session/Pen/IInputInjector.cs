// SPDX-License-Identifier: GPL-3.0-or-later

namespace Drawbold.Core.Session.Pen;

/// <summary>Posts pen input to the operating system. Called from the input reader thread only.</summary>
public interface IInputInjector
{
    /// <summary>The pen came into or went out of the tablet's range.</summary>
    void SetProximity(bool inRange);

    void Inject(in PenEvent penEvent);
}
