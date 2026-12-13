// SPDX-License-Identifier: GPL-3.0-or-later

namespace DsmSuite.DsmViewer.Application.Interfaces
{
    /// <summary>
    /// An action that can contain a sequence of sub-actions.
    /// </summary>
    public interface IMultiAction : IAction
    {
        IEnumerable<IAction> Actions { get; }
    }
}
