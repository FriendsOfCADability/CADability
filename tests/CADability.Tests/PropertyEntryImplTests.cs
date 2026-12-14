using System.Collections.Generic;
using System.Linq;
using CADability.UserInterface;

namespace CADability.Tests
{
    /// <summary>
    /// <see cref="PropertyEntryImpl"/> as the one base class of the property entries, since version 2.0 removed the
    /// interface IShowProperty and its implementation IShowPropertyImpl: an edited label reaches
    /// <c>LabelChanged</c>, handlers added through the interface get the events, and the label falls back to the
    /// string table. The entries that derived from IShowPropertyImpl (e.g. the models of a project) keep their flags.
    /// </summary>
    [TestClass]
    public class PropertyEntryImplTests
    {
        private class Entry : PropertyEntryImpl
        {
            public Entry() { }
            public Entry(string resourceId) : base(resourceId) { }
            public readonly List<string> Renamed = new List<string>();
            public override PropertyEntryType Flags => PropertyEntryType.Selectable | PropertyEntryType.LabelEditable;
            protected override void LabelChanged(string newText) => Renamed.Add(newText);
        }

        [TestMethod]
        public void AnEditedLabelIsPassedToLabelChanged()
        {
            Entry entry = new Entry();
            IPropertyEntry pe = entry;
            pe.StartEdit(false);
            pe.EndEdit(false, true, "New name");
            CollectionAssert.AreEqual(new[] { "New name" }, entry.Renamed);
        }

        [TestMethod]
        public void AnAbortedOrUnchangedEditAndAnEditedValueDoNotChangeTheLabel()
        {
            Entry entry = new Entry();
            IPropertyEntry pe = entry;
            pe.StartEdit(false);
            pe.EndEdit(true, true, "aborted");
            pe.StartEdit(false);
            pe.EndEdit(false, false, "unchanged");
            pe.StartEdit(true);
            pe.EndEdit(false, true, "a value"); // the default EndEdit no longer throws
            Assert.AreEqual(0, entry.Renamed.Count);
        }

        [TestMethod]
        public void AModelIsRenamedByEditingItsLabel()
        {
            Project project = Project.CreateSimpleProject();
            Model model = project.GetModel(0);
            ModelsProperty models = new ModelsProperty(project);
            IPropertyEntry pe = model;
            pe.Parent = models; // the property page sets the parent when it shows the entry
            pe.StartEdit(false);
            pe.EndEdit(false, true, "Renamed");
            Assert.AreEqual("Renamed", model.Name);
        }

        [TestMethod]
        public void AScheduleIsRenamedByEditingItsLabel()
        {   // taken over from the PropertyEntryEditTests of 1.11
            Schedule schedule = new Schedule(new DriveList());
            IPropertyEntry pe = schedule;
            pe.StartEdit(false);
            pe.EndEdit(false, true, "Renamed");
            Assert.AreEqual("Renamed", schedule.Name);
        }

        [TestMethod]
        public void AHandlerRemovedThroughTheInterfaceIsNoLongerCalled()
        {   // taken over from the PropertyEntryEditTests of 1.11
            IPropertyEntry pe = new Entry();
            List<StateChangedArgs.State> states = new List<StateChangedArgs.State>();
            PropertyEntryChangedStateDelegate handler = (sender, args) => states.Add(args.EventState);
            pe.PropertyEntryChangedStateEvent += handler;
            pe.Selected(null);
            pe.PropertyEntryChangedStateEvent -= handler;
            pe.UnSelected(null);
            CollectionAssert.AreEqual(new[] { StateChangedArgs.State.Selected }, states);
        }

        [TestMethod]
        public void AHandlerAddedThroughTheInterfaceIsCalled()
        {
            IPropertyEntry pe = new Entry();
            List<StateChangedArgs.State> states = new List<StateChangedArgs.State>();
            pe.PropertyEntryChangedStateEvent += (sender, args) =>
            {
                Assert.AreSame(pe, sender);
                states.Add(args.EventState);
            };
            pe.Selected(null);
            pe.UnSelected(null);
            CollectionAssert.AreEqual(new[] { StateChangedArgs.State.Selected, StateChangedArgs.State.UnSelected }, states);
        }

        [TestMethod]
        public void TheLabelTextFallsBackToTheStringTable()
        {
            Entry entry = new Entry("Models");
            Assert.AreEqual(StringTable.GetString("Models", StringTable.Category.label), entry.LabelText);
            Assert.AreEqual(entry.LabelText, entry.Label);
            entry.LabelText = "Own text";
            Assert.AreEqual("Own text", entry.Label);
            Assert.IsNull(new Entry().LabelText);
            Assert.AreEqual("", new Entry().Label, "an entry without label text and resource id has an empty label");
        }

        [TestMethod]
        public void TheModelsOfAProjectAreAGroupWithTheModelsAsSubItems()
        {
            Project project = Project.CreateSimpleProject();
            IPropertyEntry models = new ModelsProperty(project);
            Assert.AreEqual(PropertyEntryType.Selectable | PropertyEntryType.ContextMenu | PropertyEntryType.GroupTitle | PropertyEntryType.HasSubEntries, models.Flags);
            Assert.IsTrue(models.SubItems.Contains(project.GetModel(0)));
            Assert.IsFalse(string.IsNullOrEmpty(models.Label));

            IPropertyEntry model = project.GetModel(0);
            Assert.IsTrue(model.Flags.HasFlag(PropertyEntryType.LabelEditable), "a model can be renamed in the property page");
        }

        [TestMethod]
        public void OpeningAnEntryWithoutSubItemsDoesNotThrow()
        {
            IPropertyEntry pe = new Entry();
            Assert.AreEqual(0, pe.OpenOrCloseSubEntries());
            Assert.IsTrue(pe.IsOpen);
            Assert.AreEqual(0, pe.OpenOrCloseSubEntries());
            Assert.IsFalse(pe.IsOpen);
        }
    }
}
