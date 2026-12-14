// the older entries derive from IShowPropertyImpl, which is obsolete since 1.11 and removed in 2.0
#pragma warning disable CS0618
using CADability.UserInterface;

namespace CADability.Tests
{
    /// <summary>
    /// The property page reports the end of an edit with <see cref="IPropertyEntry.EndEdit"/>. The entries derived from
    /// <see cref="IShowPropertyImpl"/> rename their object in <c>LabelChanged</c>, which the empty EndEdit never called, so
    /// renaming a model, a layout view, a patch or a schedule in the property page had no effect. The EndEdit of
    /// <see cref="PropertyEntryImpl"/> threw a NotImplementedException for entries that did not override it.
    /// </summary>
    [TestClass]
    public class PropertyEntryEditTests
    {
        private class OlderEntry : IShowPropertyImpl
        {
            public readonly List<string> Renamed = new List<string>();
            public override void LabelChanged(string NewText) => Renamed.Add(NewText);
        }

        private class Entry : PropertyEntryImpl
        {
            public override PropertyEntryType Flags => PropertyEntryType.Selectable | PropertyEntryType.LabelEditable;
        }

        [TestMethod]
        public void AnEditedLabelIsPassedToLabelChanged()
        {
            OlderEntry entry = new OlderEntry();
            IPropertyEntry pe = entry;
            pe.StartEdit(false);
            pe.EndEdit(false, true, "New name");
            CollectionAssert.AreEqual(new[] { "New name" }, entry.Renamed);
        }

        [TestMethod]
        public void AnAbortedOrUnchangedEditAndAnEditedValueDoNotChangeTheLabel()
        {
            OlderEntry entry = new OlderEntry();
            IPropertyEntry pe = entry;
            pe.StartEdit(false);
            pe.EndEdit(true, true, "aborted");
            pe.StartEdit(false);
            pe.EndEdit(false, false, "unchanged");
            pe.StartEdit(true);
            pe.EndEdit(false, true, "a value");
            pe.EndEdit(false, true, "without StartEdit");
            Assert.AreEqual(0, entry.Renamed.Count);
        }

        [TestMethod]
        public void AScheduleIsRenamedByEditingItsLabel()
        {
            Schedule schedule = new Schedule(new DriveList());
            IPropertyEntry pe = schedule;
            pe.StartEdit(false);
            pe.EndEdit(false, true, "Renamed");
            Assert.AreEqual("Renamed", schedule.Name);
        }

        [TestMethod]
        public void AHandlerAddedThroughTheInterfaceIsCalledAndRemoved()
        {
            IPropertyEntry pe = new OlderEntry();
            List<StateChangedArgs.State> states = new List<StateChangedArgs.State>();
            PropertyEntryChangedStateDelegate handler = (sender, args) =>
            {
                Assert.AreSame(pe, sender);
                states.Add(args.EventState);
            };
            pe.PropertyEntryChangedStateEvent += handler;
            pe.Selected(null);
            pe.UnSelected(null);
            pe.PropertyEntryChangedStateEvent -= handler;
            pe.Selected(null);
            CollectionAssert.AreEqual(new[] { StateChangedArgs.State.Selected, StateChangedArgs.State.UnSelected }, states);
        }

        /// <summary>
        /// The property page calls <see cref="IPropertyEntry.Removed(IPropertyPage)"/>. Some entries (a block reference, a
        /// layout view, the group of views) cleaned up in the Removed of the older IPropertyTreeView, which nothing calls, so
        /// their event handlers stayed connected after the entry was removed, and the patches of a layout got a further set
        /// of model event handlers each time the layout view was shown.
        /// </summary>
        [TestMethod]
        public void NoEntryCleansUpInTheRemovedThatNothingCalls()
        {
            Type[] types = typeof(Project).Assembly.GetTypes();
            List<string> overrides = new List<string>();
            foreach (Type type in types)
            {
                foreach (System.Reflection.MethodInfo method in type.GetMethods(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly))
                {
                    if (method.Name != "Removed" || type.IsInterface || type == typeof(IShowPropertyImpl)) continue;
                    System.Reflection.ParameterInfo[] parameters = method.GetParameters();
                    if (parameters.Length == 1 && parameters[0].ParameterType == typeof(IPropertyTreeView)) overrides.Add(type.FullName!);
                }
            }
            Assert.AreEqual("", string.Join(", ", overrides));
        }

        [TestMethod]
        public void TheDefaultEndEditOfPropertyEntryImplDoesNotThrow()
        {
            IPropertyEntry pe = new Entry();
            pe.StartEdit(false);
            pe.EndEdit(false, true, "New name");
        }
    }
}
