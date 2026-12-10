IF NOT EXISTS (
    SELECT 1 FROM ScheduledJob
    WHERE ProjectId = 1
      AND ModuleClass = 'Elsa.Jobs.NightlyShells.NightlyShellsJob, Elsa.Jobs.NightlyShells'
)
BEGIN
    INSERT INTO ScheduledJob (ProjectId, Name, SecondsInterval, ModuleClass, CustomData, SequencePriority, ActiveFrom)
    VALUES (1, N'Noční administrativní skripty', 1, 'Elsa.Jobs.NightlyShells.NightlyShellsJob, Elsa.Jobs.NightlyShells', 'null', 1, GETDATE());
END;

IF NOT EXISTS (SELECT 1 FROM JobSchedule WHERE ProjectId = 1 AND Uid = 'NIGHTLY_SHELLS')
BEGIN
    INSERT INTO JobSchedule (ProjectId, ScheduledJobId, Active, CanBeStartedManually, Uid)
    SELECT ProjectId, Id, 1, 1, 'NIGHTLY_SHELLS'
    FROM ScheduledJob
    WHERE ProjectId = 1
      AND ModuleClass = 'Elsa.Jobs.NightlyShells.NightlyShellsJob, Elsa.Jobs.NightlyShells';
END;
