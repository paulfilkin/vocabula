namespace Vocabula.Terminology.Storage;

/// <summary>
/// Vocabula's own entry layout, stored in a termbase's catalogue (object type 2) so that other programs' termbase
/// viewers, Trados Studio's among them, can show its entries.  Written for Vocabula, not copied from another
/// program.  What a viewer reads from it (Docs/Research and TDD 9.8):
/// <list type="bullet">
/// <item><c>Object</c>: the background colour (<c>BackColor</c>, a Windows RGB number), whether to show flags, and
/// localisation off;</item>
/// <item><c>StyleSheet/CSS/LayoutCSS</c>: CSS added to the page;</item>
/// <item><c>StyleSheet/XSLT</c>: an XSLT 1.0 stylesheet turning the entry (full MultiTerm XML, root
/// <c>conceptGrp</c>) into HTML.  It uses no script, so it runs anywhere.  The viewer replaces the conditions
/// <c>language/@type='Source' and language/@lang='Source'</c> (and Target, and "Any index" for the rest) with the
/// languages it is showing, which puts the source language first and the target second; it marks searched text
/// with <c>highl</c> elements.</item>
/// </list>
/// </summary>
public static class VocabulaLayout
{
    public const string Name = "Vocabula layout";
    public const string Description = "Every field, the source and target languages first; history not shown.";

    /// <summary>The layout's catalogue body.</summary>
    public const string Body = """
        <Output xmlns:dt="urn:schemas-microsoft-com:datatypes"><Object><BackColor dt:dt="i4">16777215</BackColor><ShowFlags dt:dt="boolean">0</ShowFlags><BackOption dt:dt="i4">0</BackOption><BackImage></BackImage><Localization dt:dt="boolean">0</Localization><LocalizationXML/></Object><StyleSheet><CSS><Predefined></Predefined><LayoutCSS>
        body { font-family: 'Segoe UI', Arial, sans-serif; font-size: 10pt; color: #13201F; }
        .vEntry { padding: 8px 12px; }
        .vNumber { color: #52625F; font-size: 9pt; font-weight: 600; margin-bottom: 4px; }
        .vLang { margin-top: 12px; padding: 2px 0 2px 10px; border-left: 3px solid #BFCCC9; }
        .vSource { border-left-color: #0E6E6E; }
        .vTarget { border-left-color: #D97736; }
        .vLangName { color: #52625F; font-size: 8pt; font-weight: 600; text-transform: uppercase; }
        .vTerm { font-size: 13pt; font-weight: 600; margin-top: 6px; }
        .vField { margin-top: 4px; }
        .vSub { margin-left: 14px; }
        .vLabel { color: #52625F; font-size: 8pt; font-weight: 600; }
        .vValue { }
        .vLink { color: #0E6E6E; text-decoration: underline; }
        </LayoutCSS></CSS><XSLT><xsl:stylesheet version="1.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform">
        <xsl:output method="html"/>
        <xsl:template match="/conceptGrp">
        <div class="vEntry">
        <div class="vNumber">#<xsl:value-of select="concept"/></div>
        <xsl:apply-templates select="descripGrp"/>
        <xsl:apply-templates select="languageGrp[language/@type='Source' and language/@lang='Source']"><xsl:with-param name="kind" select="'vLang vSource'"/></xsl:apply-templates>
        <xsl:apply-templates select="languageGrp[language/@type='Target' and language/@lang='Target']"><xsl:with-param name="kind" select="'vLang vTarget'"/></xsl:apply-templates>
        <xsl:apply-templates select="languageGrp[language/@type='Any index' and language/@lang='Any index']"><xsl:with-param name="kind" select="'vLang'"/></xsl:apply-templates>
        </div>
        </xsl:template>
        <xsl:template match="languageGrp">
        <xsl:param name="kind" select="'vLang'"/>
        <div class="{$kind}">
        <div class="vLangName"><xsl:value-of select="language/@type"/></div>
        <xsl:apply-templates select="descripGrp"/>
        <xsl:for-each select="termGrp">
        <div class="vTerm"><xsl:apply-templates select="term/node()"/></div>
        <xsl:apply-templates select="descripGrp"/>
        </xsl:for-each>
        </div>
        </xsl:template>
        <xsl:template match="descripGrp">
        <div class="vField">
        <span class="vLabel"><xsl:value-of select="descrip/@type"/></span><br/>
        <span class="vValue"><xsl:apply-templates select="descrip/node()"/></span>
        <xsl:if test="descripGrp"><div class="vSub"><xsl:apply-templates select="descripGrp"/></div></xsl:if>
        </div>
        </xsl:template>
        <xsl:template match="xref"><span class="vLink"><xsl:apply-templates/></span></xsl:template>
        <xsl:template match="highl"><span class="highlighttext"><xsl:apply-templates/></span></xsl:template>
        </xsl:stylesheet></XSLT></StyleSheet></Output>
        """;
}
