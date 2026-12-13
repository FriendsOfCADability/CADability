namespace CADability.UserInterface
{
    /// <summary>
    /// The <see cref="IPropertyEntry"/> implementation for the models contained in a <see cref="Project"/>.
    /// </summary>

    public class ModelsProperty : IShowPropertyImpl, ICommandHandler
    {
        private Project project;
        /// <summary>
        /// Creates the entry for the models of <paramref name="project"/>.
        /// </summary>
        /// <param name="project">The project whose models are listed</param>
        public ModelsProperty(Project project)
        {
            this.project = project;
            base.resourceIdInternal = "Models";
        }
        /// <inheritdoc/>
        public override PropertyEntryType Flags
        {
            get
            {
                PropertyEntryType flags = PropertyEntryType.Selectable | PropertyEntryType.ContextMenu;
                flags |= PropertyEntryType.GroupTitle;
                if (SubItems.Length > 0) flags |= PropertyEntryType.HasSubEntries;
                return flags;
            }
        }
        /// <inheritdoc/>
        public override MenuWithHandler[] ContextMenu
        {
            get 
            {
            return MenuResource.LoadMenuDefinition("MenuId.Models", false, this);
            }
        }
        IPropertyEntry[] subEntries;
        /// <inheritdoc/>
        public override IPropertyEntry[] SubItems
        {
            get
            {
                if (subEntries == null)
                {
                    subEntries = new IPropertyEntry[project.GetModelCount()];
                    for (int i = 0; i < project.GetModelCount(); ++i)
                    {
                        subEntries[i] = project.GetModel(i) as IPropertyEntry;
                    }
                }
                return subEntries;
            }
        }
        /// <summary>
        /// The project whose models are listed by this entry.
        /// </summary>
        public Project Project
        {
            get
            {
                return project;
            }
        }
        /// <inheritdoc/>
        public override void Refresh()
        {
            subEntries = null;
            if (propertyTreeView != null)
            {
                propertyTreeView.Refresh(this);
            }
        }
        #region ICommandHandler Members
        private void AddModel()
        {
            Model m = new Model();
            int ind = 1;
            string name = StringTable.GetFormattedString("Model.Default.Name", ind);
            while (project.FindModel(name) != null)
            {
                ++ind;
                name = StringTable.GetFormattedString("Model.Default.Name", ind);
            }
            m.Name = name;
            project.AddModel(m);
            subEntries = null;
            if (propertyTreeView != null)
            {
                propertyTreeView.Refresh(this);
                propertyTreeView.OpenSubEntries(this, true);
            }
        }
        private void ImportModel()
        {
            Project pr = Project.ReadFromFile(null); // macht den open dialog
            if (pr != null)
            {
                for (int i = 0; i < pr.GetModelCount(); ++i)
                {
                    Model m = pr.GetModel(i);
                    string name = m.Name;
                    int ind = 1;
                    while (project.FindModel(name) != null)
                    {
                        name = m.Name + ind.ToString();
                        ++ind;
                    }
                    m.Name = name;
                    project.AddModel(m);
                }
            }
            subEntries = null;
            if (propertyTreeView != null)
            {
                propertyTreeView.Refresh(this);
                propertyTreeView.OpenSubEntries(this, true);
            }
        }
        bool ICommandHandler.OnCommand(string MenuId)
        {
            switch (MenuId)
            {
                case "MenuId.Models.Add":
                    AddModel();
                    return true;
                case "MenuId.Models.Import":
                    ImportModel();
                    return true;
            }
            return false;
        }
        bool ICommandHandler.OnUpdateCommand(string MenuId, CommandState CommandState)
        {
            // TODO:  Add ModelsProperty.OnUpdateCommand implementation
            return false;
        }
        void ICommandHandler.OnSelected(MenuWithHandler selectedMenuItem, bool selected) { }

        #endregion
    }
}
