CREATE PROC Web.GlobalView_Upd(
	@Name NVARCHAR(50),
	@ViewType TINYINT,
	@SavedObject NVARCHAR(MAX)
)
AS
/*	Saves a view for everyone, for an administrator of the web app.  The user their queries run as is shared with people who aren't administrators, so
	it can't have the ManageGlobalViews role that DBADash.SavedViews_Upd checks.  The web app checks who it is for before it calls this. */
SET NOCOUNT ON
UPDATE DBADash.SavedViews
SET SavedObject = @SavedObject,
	ModifiedDate = SYSUTCDATETIME()
WHERE UserID = -1
AND ViewType = @ViewType
AND Name = @Name

IF @@ROWCOUNT = 0
BEGIN
	INSERT INTO DBADash.SavedViews(UserID,Name,ViewType,SavedObject)
	VALUES(-1,@Name,@ViewType,@SavedObject)
END
