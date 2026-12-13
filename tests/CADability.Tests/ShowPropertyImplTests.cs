using System.Collections.Generic;
using System.Linq;
using CADability.UserInterface;

namespace CADability.Tests
{
    /// <summary>
    /// <see cref="IShowPropertyImpl"/> without the interface IShowProperty of version 1.x: the derived entries describe
    /// themselves with <see cref="IPropertyEntry.Flags"/> and <see cref="IPropertyEntry.SubItems"/>, an edited label
    /// reaches <see cref="IShowPropertyImpl.LabelChanged"/>, and handlers added through the interface get the events.
    /// </summary>
    [TestClass]
    public class ShowPropertyImplTests
    {
        private class Entry : IShowPropertyImpl
        {
            public readonly List<string> Renamed = new List<string>();
            public override void LabelChanged(string NewText) => Renamed.Add(NewText);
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
            pe.EndEdit(false, true, "a value");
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
        public void AnEntryWithoutValueAndSubItemsIsOnlySelectable()
        {
            IPropertyEntry pe = new Entry();
            Assert.AreEqual(PropertyEntryType.Selectable, pe.Flags);
            Assert.AreEqual(0, pe.SubItems.Length);
        }

        [TestMethod]
        public void TheModelsOfAProjectAreAGroupWithTheModelsAsSubItems()
        {
            Project project = Project.CreateSimpleProject();
            IPropertyEntry models = new ModelsProperty(project);
            Assert.AreEqual(PropertyEntryType.Selectable | PropertyEntryType.ContextMenu | PropertyEntryType.GroupTitle | PropertyEntryType.HasSubEntries, models.Flags);
            Assert.IsTrue(models.SubItems.Contains(project.GetModel(0)));

            IPropertyEntry model = project.GetModel(0);
            Assert.IsTrue(model.Flags.HasFlag(PropertyEntryType.LabelEditable), "a model can be renamed in the property page");
        }
    }
}
